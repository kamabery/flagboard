using System.Text.RegularExpressions;
using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenFeature;
using flagboard.api.Services;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Controllers;

/// <summary>
/// The flag grid (docs/PRODUCT.md, feature 2): one registered app's flags across environments, read-only, from the table
/// named after the app in the central flag store. Behind the <c>flag-grid</c> flag, and for signed-in users only.
/// </summary>
/// <remarks>
/// The app name reaches a table name, so it is held to Azure's table-name rule before any storage call, and the table is
/// read whole with no OData filter for it to be spliced into. Only the four columns the grid shows are selected:
/// flagboard's Reader role covers every app's table, and nothing else on a row is this endpoint's to expose.
/// </remarks>
[ApiController]
[Route("Apps/{name}/flags")]
public sealed partial class AppFlagsController(
    IFlagStoreTables store,
    IFeatureClient flags,
    IConfiguration configuration,
    ILogger<AppFlagsController> logger) : ControllerBase
{
    /// <summary>The app role that may toggle a flag (J-053).</summary>
    public const string AdminRole = "FlagAdmin";

    /// <summary>The environments that come first, in this order; any others follow alphabetically.</summary>
    private static readonly string[] KnownEnvironments = ["preview", "dev", "staging", "prod"];

    private static readonly string[] Columns = ["PartitionKey", "RowKey", TableFlagProvider.EnabledColumn, DescriptionColumn];

    private const string DescriptionColumn = "Description";

    /// <summary>The <c>entity.type</c> of the grid's logs; <c>entity.id</c> is the app name, the only key a table has.</summary>
    private const string EntityType = "AppFlags";

    /// <param name="App">The app, which is also its table's name.</param>
    /// <param name="Environments">The table's distinct PartitionKeys: preview, dev, staging, prod (those present), then
    /// any others A-Z.</param>
    /// <param name="Flags">One per flag key (RowKey), A-Z.</param>
    /// <param name="CanToggle">Whether the grid offers its switches (J-053): <c>flag-toggle</c> is on and the caller holds
    /// FlagAdmin, or sign-in is off. It only shapes the UI; the toggle's own role check is the gate.</param>
    public record AppFlagGrid(string App, IReadOnlyList<string> Environments, IReadOnlyList<AppFlag> Flags, bool CanToggle);

    /// <param name="Key">The flag key: the row's RowKey.</param>
    /// <param name="Description">The first non-empty Description on any of the flag's rows, or null.</param>
    /// <param name="Enabled">Per environment, that row's Enabled; null where the flag has no row there (not
    /// registered), which is not the same as false. Every environment in the grid is present.</param>
    public record AppFlag(string Key, string? Description, IReadOnlyDictionary<string, bool?> Enabled);

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]{2,62}$")]
    private static partial Regex TableName();

    /// <summary>Azure's table-name rule: 3 to 63 letters and digits, starting with a letter.</summary>
    internal static bool IsTableName(string name) => TableName().IsMatch(name);

    /// <summary>Sign-in is on when <c>Auth:Authority</c> is set, as <see cref="Startup.AuthConfigurator"/> decides.</summary>
    internal static bool SignInOn(IConfiguration configuration) => !string.IsNullOrWhiteSpace(configuration["Auth:Authority"]);

    [HttpGet(Name = "GetAppFlags")]
    [Authorize]
    [EndpointSummary("One app's flags across environments, read-only")]
    [ProducesResponseType<AppFlagGrid>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<AppFlagGrid>> Get(string name, CancellationToken cancellationToken)
    {
        // Every log line of the grid, and the request span, name the app it was asked for, so a miss can be tied to
        // it. The route value is {name}, not {id}, so EntityScopeFilter does not open this scope; it is opened here,
        // before the name is checked, so a refusal carries the name it refused. The name is only a log dimension.
        using var scope = logger.ForEntity(EntityType, name);

        // Dark until a human turns it on: off, the endpoint does not exist.
        if (!await flags.GetBooleanValueAsync("flag-grid", false, FlagContext.For(User), cancellationToken: cancellationToken))
            return NotFound();

        if (!IsTableName(name))
        {
            logger.AppNameRefused();
            return Problem(
                detail: "An app name is an Azure table name: 3 to 63 letters and digits, starting with a letter.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (store.Table(name) is not { } table)
        {
            logger.FlagStoreNotConnected();
            return Problem(detail: "No flag store is connected.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var rows = new List<TableEntity>();
        try
        {
            await foreach (var row in table.QueryAsync<TableEntity>((string?)null, null, Columns, cancellationToken))
                rows.Add(row);
        }
        catch (RequestFailedException e) when (e.Status == StatusCodes.Status404NotFound)
        {
            logger.AppTableNotFound(name);
            return Problem(detail: $"The flag store has no table named {name}.", statusCode: StatusCodes.Status404NotFound);
        }
        catch (RequestFailedException e)
        {
            // Unreachable, throttled or refused (a missing Reader grant is a 403): the store is unavailable to this read,
            // which is a 503 with no stack trace, not a 500.
            logger.AppTableUnreadable(name, e.Status);
            return Problem(detail: "The flag store could not be read.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var canToggle = await flags.GetBooleanValueAsync("flag-toggle", false, FlagContext.For(User), cancellationToken: cancellationToken)
            && (!SignInOn(configuration) || User.IsInRole(AdminRole));
        var grid = Build(name, rows) with { CanToggle = canToggle };
        logger.FlagGridRead(name, grid.Flags.Count, grid.Environments.Count);
        return Ok(grid);
    }

    private static AppFlagGrid Build(string app, IReadOnlyCollection<TableEntity> rows)
    {
        var environments = rows.Select(r => r.PartitionKey).Distinct(StringComparer.Ordinal)
            .OrderBy(e => Array.IndexOf(KnownEnvironments, e) is var i and >= 0 ? i : KnownEnvironments.Length)
            .ThenBy(e => e, StringComparer.Ordinal)
            .ToList();

        var flags = rows.GroupBy(r => r.RowKey, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var byEnvironment = g.ToDictionary(r => r.PartitionKey, StringComparer.Ordinal);
                var enabled = environments.ToDictionary(
                    e => e,
                    e => byEnvironment.TryGetValue(e, out var row) ? row.GetBoolean(TableFlagProvider.EnabledColumn) ?? false : (bool?)null,
                    StringComparer.Ordinal);
                var description = environments
                    .Select(e => byEnvironment.TryGetValue(e, out var row) ? row.GetString(DescriptionColumn) : null)
                    .FirstOrDefault(d => !string.IsNullOrWhiteSpace(d));
                return new AppFlag(g.Key, description, enabled);
            })
            .ToList();

        return new AppFlagGrid(app, environments, flags, CanToggle: false);
    }
}

/// <summary>The flag grid's log lines; misses and refusals at Information, the read at Debug, as <see cref="AppLog"/>.</summary>
internal static partial class AppFlagsLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Flag grid refused an app name that is not a table name")]
    public static partial void AppNameRefused(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag grid has no flag store to read")]
    public static partial void FlagStoreNotConnected(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Flag grid found no table for {App}")]
    public static partial void AppTableNotFound(this ILogger logger, string app);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag grid could not read the table of {App}: {Status}")]
    public static partial void AppTableUnreadable(this ILogger logger, string app, int status);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Read the flag grid of {App}: {Flags} flags in {Environments} environments")]
    public static partial void FlagGridRead(this ILogger logger, string app, int flags, int environments);
}
