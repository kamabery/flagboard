using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using flagboard.api.Services;

namespace flagboard.api.Controllers;

/// <summary>
/// History (docs/PRODUCT.md, feature 4, J-055): the newest <see cref="Limit"/> rows of one app's <c>&lt;name&gt;audit</c>
/// table, newest first, read-only, for signed-in users only. Not behind a flag: the human chose to ship it live.
/// </summary>
/// <remarks>
/// <para>
/// The app name reaches a table name, so it is held to Azure's table-name rule before any storage call. The only filter is
/// the constant partition <see cref="FlagAudit.Partition"/>; nothing the caller sends is spliced into it. Only the six
/// columns the screen shows are selected.
/// </para>
/// <para>
/// Newest first is the table's own order: <see cref="FlagAudit.Entry"/> keys each row by inverted ticks. At most
/// <see cref="Limit"/> + 1 rows are read, with that page size, so <see cref="AppHistory.More"/> can be told without
/// reading the whole table. A row written by hand without the audit columns is skipped, not a failure.
/// </para>
/// </remarks>
[ApiController]
[Route("Apps/{name}/history")]
public sealed class AppHistoryController(IFlagStoreTables store, ILogger<AppHistoryController> logger) : ControllerBase
{
    /// <summary>How many entries the history shows.</summary>
    public const int Limit = 50;

    /// <summary>The <c>entity.type</c> of the history's logs; <c>entity.id</c> is the app name.</summary>
    private const string EntityType = "AppHistory";

    private static readonly string[] Columns =
    [
        FlagAudit.FlagColumn, FlagAudit.EnvironmentColumn, FlagAudit.OldValueColumn, FlagAudit.NewValueColumn,
        RegisteredAppsReader.WhoColumn, RegisteredAppsReader.WhenColumn,
    ];

    private static readonly string Filter = TableClient.CreateQueryFilter($"PartitionKey eq {FlagAudit.Partition}");

    /// <param name="App">The app, as asked for.</param>
    /// <param name="Entries">At most 50 changes, newest first.</param>
    /// <param name="More">Whether the audit table holds more than the entries shown.</param>
    public sealed record AppHistory(string App, IReadOnlyList<AuditEntry> Entries, bool More);

    /// <param name="Flag">The flag key that was toggled.</param>
    /// <param name="Environment">The environment it was toggled in.</param>
    /// <param name="OldValue">Its value before.</param>
    /// <param name="NewValue">Its value after.</param>
    /// <param name="Who">Who toggled it (<see cref="FlagAudit.Who"/>); empty when the row has no <c>Who</c>.</param>
    /// <param name="When">When.</param>
    public sealed record AuditEntry(string Flag, string Environment, bool OldValue, bool NewValue, string Who, DateTimeOffset When);

    [HttpGet(Name = "GetAppHistory")]
    [Authorize]
    [EndpointSummary("One app's newest 50 flag changes, newest first, read-only")]
    [ProducesResponseType<AppHistory>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<AppHistory>> Get(string name, CancellationToken cancellationToken)
    {
        // The route value is {name}, not {id}, so EntityScopeFilter does not open this scope; it is opened here, before the
        // name is checked, so a refusal carries the name it refused, as the grid's.
        using var scope = logger.ForEntity(EntityType, name);

        if (!AppFlagsController.IsTableName(name))
        {
            logger.HistoryNameRefused();
            return Problem(
                detail: "An app name is an Azure table name: 3 to 63 letters and digits, starting with a letter.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var auditName = FlagAudit.TableOf(name);
        if (store.Table(auditName) is not { } audit)
        {
            logger.HistoryStoreNotConnected();
            return Problem(detail: "No flag store is connected.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // A name of 59 to 63 characters is a table name, but "<name>audit" is not: no such table can exist, so no
        // change can have been recorded. Answered without asking the store, which would refuse the name.
        if (!AppFlagsController.IsTableName(auditName))
        {
            logger.HistoryAuditTableNotFound(name);
            return Ok(new AppHistory(name, [], More: false));
        }

        var rows = new List<TableEntity>(Limit + 1);
        try
        {
            await foreach (var row in audit.QueryAsync<TableEntity>(Filter, Limit + 1, Columns, cancellationToken))
            {
                rows.Add(row);
                if (rows.Count > Limit) break;
            }
        }
        catch (RequestFailedException e) when (e.Status == StatusCodes.Status404NotFound)
        {
            // No audit table is no change yet: the app was never toggled (or is not registered).
            logger.HistoryAuditTableNotFound(name);
            return Ok(new AppHistory(name, [], More: false));
        }
        catch (RequestFailedException e)
        {
            // Unreachable, throttled or refused (a missing Reader grant is a 403): a 503 with no stack trace, not a 500.
            logger.HistoryUnreadable(name, e.Status);
            return Problem(detail: "The flag store could not be read.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var entries = rows.Take(Limit)
            .Select(Read)
            .OfType<AuditEntry>()
            .OrderByDescending(e => e.When)
            .ToList();
        var history = new AppHistory(name, entries, More: rows.Count > Limit);
        logger.HistoryRead(name, entries.Count, history.More);
        return Ok(history);
    }

    /// <summary>The row as an entry, or null when it lacks a column the entry cannot do without.</summary>
    private static AuditEntry? Read(TableEntity row) =>
        row.GetString(FlagAudit.FlagColumn) is { } flag
        && row.GetString(FlagAudit.EnvironmentColumn) is { } environment
        && row.GetBoolean(FlagAudit.OldValueColumn) is { } oldValue
        && row.GetBoolean(FlagAudit.NewValueColumn) is { } newValue
        && row.GetDateTimeOffset(RegisteredAppsReader.WhenColumn) is { } when
            ? new AuditEntry(flag, environment, oldValue, newValue, row.GetString(RegisteredAppsReader.WhoColumn) ?? "", when)
            : null;
}

/// <summary>The history's log lines: refusals and misses at Information, failures at Warning, the read at Debug.</summary>
internal static partial class AppHistoryLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "History refused an app name that is not a table name")]
    public static partial void HistoryNameRefused(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "History has no flag store to read")]
    public static partial void HistoryStoreNotConnected(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "History found no audit table for {App}")]
    public static partial void HistoryAuditTableNotFound(this ILogger logger, string app);

    [LoggerMessage(Level = LogLevel.Warning, Message = "History could not read the audit table of {App}: {Status}")]
    public static partial void HistoryUnreadable(this ILogger logger, string app, int status);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Read the history of {App}: {Entries} entries, more: {More}")]
    public static partial void HistoryRead(this ILogger logger, string app, int entries, bool more);
}
