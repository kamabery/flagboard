using Azure.Data.Tables;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// <c>flags register</c> (F8, F10): adds each manifest flag missing from an environment, ON in <c>preview</c> (so a
/// job's feature shows on its preview) and the manifest default elsewhere. A row that exists is never touched, so a
/// value a human set survives. Runs with the deploy identity (Table Data Contributor), never the app's own.
/// </summary>
public sealed class FlagRegistrar(TableClient table, FlagManifest manifest)
{
    public const string Preview = "preview";

    public static readonly IReadOnlyList<string> Environments = [Preview, "dev", "staging", "prod"];

    /// <summary>Adds the missing rows and returns how many it added.</summary>
    public async Task<int> RegisterAsync(CancellationToken cancellationToken)
    {
        var present = new HashSet<(string, string)>();
        await foreach (var row in table.QueryAsync<TableEntity>((string?)null, select: ["PartitionKey", "RowKey"], cancellationToken: cancellationToken))
            present.Add((row.PartitionKey, row.RowKey));

        var added = 0;
        foreach (var flag in manifest.Flags)
            foreach (var env in Environments.Where(e => !present.Contains((e, flag.Key))))
            {
                var row = new TableEntity(env, flag.Key) { [TableFlagProvider.EnabledColumn] = env == Preview || flag.Default };
                await table.AddEntityAsync(row, cancellationToken);
                added++;
            }
        return added;
    }
}
