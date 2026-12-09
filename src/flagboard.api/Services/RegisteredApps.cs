using Azure;
using Azure.Data.Tables;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Services;

/// <summary>An app registered in the flag store: one table of the flag store account (J-051).</summary>
/// <param name="Name">The table's name, which is the app's name.</param>
/// <param name="FlagCount">How many distinct flag keys (RowKeys) the table holds, across every environment.</param>
/// <param name="Environments">One entry per environment (PartitionKey) present in the table, in pipeline order:
/// preview, dev, staging, prod, then any other A to Z.</param>
/// <param name="LastChange">The newest row of the app's audit table, or null when it has none.</param>
public sealed record RegisteredApp(string Name, int FlagCount, IReadOnlyList<EnvironmentFlags> Environments, LastChange? LastChange);

/// <param name="Environment">The environment, the rows' PartitionKey.</param>
/// <param name="Enabled">How many of its rows are on (<c>Enabled</c> true).</param>
/// <param name="Total">How many rows it has.</param>
public sealed record EnvironmentFlags(string Environment, int Enabled, int Total);

/// <param name="Who">Who toggled, the audit row's <c>Who</c>.</param>
/// <param name="When">When, the audit row's <c>When</c>.</param>
public sealed record LastChange(string Who, DateTimeOffset When);

/// <summary>
/// Reads the flag store account for the apps list: every table but the audit tables is an app, and its audit table is
/// <c>&lt;app&gt;audit</c>.
/// </summary>
/// <remarks>
/// <para>
/// The audit-row contract, which the Toggle feature writes and this reads: one row per change in <c>&lt;app&gt;audit</c>,
/// keys free, with <see cref="WhoColumn"/> (a string) and <see cref="WhenColumn"/> (a DateTimeOffset); the row with the
/// newest <c>When</c> is the last change. A row without <c>When</c> is skipped.
/// </para>
/// <para>
/// Discovery skips every table whose name ends in <c>audit</c> (any case), so an app may not be named that way;
/// IaC/flagstore refuses such names.
/// </para>
/// <para>
/// Cost: every request reads every row of every app's table and audit table (only the columns it needs). Fine for a
/// handful of apps; a large store would want a cache or a summary row.
/// </para>
/// </remarks>
/// <param name="account">The flag store account, or null when no store is configured (a manifest-only preview).</param>
public sealed class RegisteredAppsReader(TableServiceClient? account)
{
    public const string AuditSuffix = "audit";
    public const string WhoColumn = "Who";
    public const string WhenColumn = "When";

    private static readonly string[] PipelineOrder = ["preview", "dev", "staging", "prod"];
    private static readonly string[] FlagColumns = ["PartitionKey", "RowKey", TableFlagProvider.EnabledColumn];
    private static readonly string[] AuditColumns = [WhoColumn, WhenColumn];

    /// <summary>Every registered app, sorted by name A to Z. Throws when the store is configured but cannot be read.</summary>
    public async Task<IReadOnlyList<RegisteredApp>> ReadAsync(CancellationToken cancellationToken)
    {
        if (account is null) return [];

        var tables = await ListTablesAsync(cancellationToken);
        var apps = new List<RegisteredApp>();
        foreach (var name in tables.Where(t => !IsAudit(t)).Order(StringComparer.OrdinalIgnoreCase))
            apps.Add(await SummarizeAsync(name, tables, cancellationToken));

        return apps;
    }

    /// <summary>
    /// The app named <paramref name="name"/> (table names are case-insensitive), the same summary as its list item; null
    /// when no store is configured or no app table has that name (an audit table is not an app). Throws when the store is
    /// configured but cannot be read.
    /// </summary>
    /// <remarks>The name is only compared with the listed table names, never put into a query.</remarks>
    public async Task<RegisteredApp?> ReadOneAsync(string name, CancellationToken cancellationToken)
    {
        if (account is null) return null;

        var tables = await ListTablesAsync(cancellationToken);
        var table = tables.FirstOrDefault(t => !IsAudit(t) && string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
        return table is null ? null : await SummarizeAsync(table, tables, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken cancellationToken)
    {
        var tables = new List<string>();
        await foreach (var table in account!.QueryAsync((string?)null, null, cancellationToken))
            tables.Add(table.Name);
        return tables;
    }

    private async Task<RegisteredApp> SummarizeAsync(string name, IReadOnlyList<string> tables, CancellationToken cancellationToken)
    {
        var (flagCount, environments) = await ReadFlagsAsync(name, cancellationToken);
        var audit = tables.FirstOrDefault(t => string.Equals(t, name + AuditSuffix, StringComparison.OrdinalIgnoreCase));
        var lastChange = audit is null ? null : await ReadLastChangeAsync(audit, cancellationToken);
        return new RegisteredApp(name, flagCount, environments, lastChange);
    }

    private static bool IsAudit(string table) => table.EndsWith(AuditSuffix, StringComparison.OrdinalIgnoreCase);

    private async Task<(int FlagCount, IReadOnlyList<EnvironmentFlags> Environments)> ReadFlagsAsync(string name, CancellationToken cancellationToken)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, (int Enabled, int Total)>(StringComparer.Ordinal);
        await foreach (var row in account!.GetTableClient(name).QueryAsync<TableEntity>((string?)null, null, FlagColumns, cancellationToken))
        {
            keys.Add(row.RowKey);
            var (enabled, total) = counts.GetValueOrDefault(row.PartitionKey);
            counts[row.PartitionKey] = (enabled + (row.GetBoolean(TableFlagProvider.EnabledColumn) == true ? 1 : 0), total + 1);
        }

        var environments = counts
            .OrderBy(c => Array.IndexOf(PipelineOrder, c.Key) is var i and >= 0 ? i : PipelineOrder.Length)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => new EnvironmentFlags(c.Key, c.Value.Enabled, c.Value.Total))
            .ToList();
        return (keys.Count, environments);
    }

    private async Task<LastChange?> ReadLastChangeAsync(string audit, CancellationToken cancellationToken)
    {
        LastChange? newest = null;
        try
        {
            await foreach (var row in account!.GetTableClient(audit).QueryAsync<TableEntity>((string?)null, null, AuditColumns, cancellationToken))
            {
                if (row.GetDateTimeOffset(WhenColumn) is not { } when) continue;
                if (newest is null || when > newest.When) newest = new LastChange(row.GetString(WhoColumn) ?? "", when);
            }
        }
        catch (RequestFailedException e) when (e.Status == 404)
        {
            // Listed a moment ago, gone now: no audit table is no last change.
            return null;
        }

        return newest;
    }
}
