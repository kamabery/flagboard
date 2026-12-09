using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Mvc;
using OpenFeature;
using flagboard.api.Services;
using flagboard.api.Startup;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Controllers;

/// <summary>
/// Toggle one flag on the grid (J-053, docs/PRODUCT.md feature 3): a FlagAdmin writes one row's <c>Enabled</c> in the
/// table named after the app in the central flag store, audited first to <c>&lt;app&gt;audit</c>. Behind
/// <c>flag-toggle</c>.
/// </summary>
/// <remarks>
/// <para>
/// The app name reaches a table name, so it is held to Azure's table-name rule before any storage call. The environment
/// and key are never spliced into a filter: the one row is read by PartitionKey and RowKey, and written back with the
/// ETag that read returned, so a change made since is refused (409) rather than overwritten. Nothing is ever created in
/// the app's table: a missing row is a 404.
/// </para>
/// <para>
/// Order: read the row, check it against <see cref="FlagToggle.Expected"/>, add the audit row, then update the flag row.
/// An audit row that cannot be written refuses the toggle (503). A flag update that fails after the audit row was
/// written deletes that audit row again; a process that dies between the two leaves it behind.
/// </para>
/// </remarks>
[ApiController]
[Route("Apps/{name}/flags/{environment}/{key}")]
public sealed partial class FlagToggleController(
    IFlagStoreTables store,
    IFeatureClient flags,
    TimeProvider clock,
    ILogger<FlagToggleController> logger) : ControllerBase
{
    /// <summary>The <c>entity.type</c> of a toggle's logs; <c>entity.id</c> is the app name, as the grid's.</summary>
    private const string EntityType = "AppFlags";

    private static readonly string[] Columns = ["PartitionKey", "RowKey", TableFlagProvider.EnabledColumn];

    /// <param name="Enabled">The value to write.</param>
    /// <param name="Expected">The value the grid showed: the row must still hold it, or the toggle is refused (409).</param>
    public sealed record FlagToggle
    {
        public required bool Enabled { get; init; }
        public required bool Expected { get; init; }
    }

    /// <summary>One flag row's value: after the toggle (200), or as it is now when the toggle was refused (409).</summary>
    public sealed record FlagState(string App, string Environment, string Key, bool Enabled);

    [HttpPut(Name = "ToggleAppFlag")]
    [RequireRole(AppFlagsController.AdminRole)]
    [EndpointSummary("Turn one app's flag on or off in one environment, audited")]
    [ProducesResponseType<FlagState>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<FlagState>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<FlagState>> Toggle(string name, string environment, string key, FlagToggle body,
        CancellationToken cancellationToken)
    {
        using var scope = logger.ForEntity(EntityType, name);

        // Dark until a human turns it on: off, the endpoint does not exist, and no storage call is made.
        if (!await flags.GetBooleanValueAsync("flag-toggle", false, FlagContext.For(User), cancellationToken: cancellationToken))
            return NotFound();

        if (!AppFlagsController.IsTableName(name))
        {
            logger.ToggleNameRefused();
            return Problem(
                detail: "An app name is an Azure table name: 3 to 63 letters and digits, starting with a letter.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!IsKey(environment) || !IsKey(key))
        {
            logger.ToggleKeyRefused();
            return Problem(detail: "An environment or flag key may not hold / \\ # ? or a control character.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (store.Table(name) is not { } table || store.Table(FlagAudit.TableOf(name)) is not { } audit)
        {
            logger.ToggleStoreNotConnected();
            return Problem(detail: "No flag store is connected.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        TableEntity row;
        try
        {
            row = (await table.GetEntityAsync<TableEntity>(environment, key, Columns, cancellationToken)).Value;
        }
        catch (RequestFailedException e) when (e.Status == StatusCodes.Status404NotFound)
        {
            logger.ToggleRowNotFound(environment, key);
            return Problem(detail: $"{name} has no flag {key} in {environment}.", statusCode: StatusCodes.Status404NotFound);
        }
        catch (RequestFailedException e)
        {
            logger.ToggleStoreFailed(environment, key, e.Status);
            return Problem(detail: "The flag store could not be read.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var current = row.GetBoolean(TableFlagProvider.EnabledColumn) ?? false;
        if (current != body.Expected)
        {
            logger.ToggleConflict(environment, key);
            return Conflict(new FlagState(name, environment, key, current));
        }

        var entry = FlagAudit.Entry(key, environment, current, body.Enabled, FlagAudit.Who(User), clock.GetUtcNow());
        try
        {
            await audit.AddEntityAsync(entry, cancellationToken);
        }
        catch (RequestFailedException e)
        {
            // No audit table (404), no write grant (403) or any other failure: a toggle nobody can trace is refused.
            logger.ToggleAuditFailed(environment, key, e.Status);
            return Problem(detail: "The change could not be audited, so it was not made.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            var update = new TableEntity(environment, key) { [TableFlagProvider.EnabledColumn] = body.Enabled };
            await table.UpdateEntityAsync(update, row.ETag, TableUpdateMode.Merge, cancellationToken);
        }
        catch (RequestFailedException e)
        {
            await UndoAuditAsync(audit, entry, environment, key);

            if (e.Status == StatusCodes.Status412PreconditionFailed)
            {
                logger.ToggleConflict(environment, key);
                return Conflict(new FlagState(name, environment, key, await ReadCurrentAsync(table, environment, key, current)));
            }

            logger.ToggleStoreFailed(environment, key, e.Status);
            return Problem(detail: "The flag could not be written.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        logger.FlagToggled(environment, key, current, body.Enabled);
        return Ok(new FlagState(name, environment, key, body.Enabled));
    }

    /// <summary>The row's value now, after a 412 said it changed; <paramref name="fallback"/> is unchanged, so its opposite
    /// is the best guess when it cannot be read.</summary>
    private static async Task<bool> ReadCurrentAsync(TableClient table, string environment, string key, bool fallback)
    {
        try
        {
            var row = (await table.GetEntityAsync<TableEntity>(environment, key, Columns, CancellationToken.None)).Value;
            return row.GetBoolean(TableFlagProvider.EnabledColumn) ?? false;
        }
        catch (RequestFailedException)
        {
            return !fallback;
        }
    }

    /// <summary>Deletes the audit row of a change that did not happen. Not cancelled with the request: it must land.</summary>
    private async Task UndoAuditAsync(TableClient audit, TableEntity entry, string environment, string key)
    {
        try
        {
            await audit.DeleteEntityAsync(entry.PartitionKey, entry.RowKey, ETag.All, CancellationToken.None);
        }
        catch (RequestFailedException e)
        {
            logger.ToggleAuditUndoFailed(environment, key, entry.RowKey, e.Status);
        }
    }

    /// <summary>A PartitionKey or RowKey Azure accepts: no / \ # ?, no control character, 1 KiB at most.</summary>
    private static bool IsKey(string value) =>
        value.Length is > 0 and <= 512 && !value.Any(c => c is '/' or '\\' or '#' or '?' || char.IsControl(c));
}

/// <summary>The toggle's log lines: refusals and misses at Information, failures at Warning, the change itself at
/// Information, as <see cref="AppFlagsLog"/>.</summary>
internal static partial class FlagToggleLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Flag toggle refused an app name that is not a table name")]
    public static partial void ToggleNameRefused(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag toggle refused an environment or key that is not a table key")]
    public static partial void ToggleKeyRefused(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag toggle has no flag store to write")]
    public static partial void ToggleStoreNotConnected(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag toggle found no row for {Key} in {Environment}")]
    public static partial void ToggleRowNotFound(this ILogger logger, string environment, string key);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag toggle of {Key} in {Environment} refused: the row changed since the grid loaded")]
    public static partial void ToggleConflict(this ILogger logger, string environment, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag toggle of {Key} in {Environment} refused: the audit row could not be written ({Status})")]
    public static partial void ToggleAuditFailed(this ILogger logger, string environment, string key, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag toggle of {Key} in {Environment} could not delete its audit row {AuditRowKey} ({Status})")]
    public static partial void ToggleAuditUndoFailed(this ILogger logger, string environment, string key, string auditRowKey, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag toggle of {Key} in {Environment} failed at the flag store ({Status})")]
    public static partial void ToggleStoreFailed(this ILogger logger, string environment, string key, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "Toggled {Key} in {Environment} from {OldValue} to {NewValue}")]
    public static partial void FlagToggled(this ILogger logger, string environment, string key, bool oldValue, bool newValue);
}
