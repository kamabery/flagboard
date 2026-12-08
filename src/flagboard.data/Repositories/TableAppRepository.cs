using System.Globalization;
using Azure;
using Azure.Data.Tables;

namespace flagboard.data.Repositories;

/// <summary>
/// The App repository when there is no SQL database (<c>Database:Provider=none</c>): one Azure Table.
/// </summary>
/// <remarks>
/// <para>Every row is in one partition, keyed by the id zero-padded, so a partition scan comes back in id order and
/// a point read is a single lookup. That is right for a sample-sized table; a real one picks a partition key that
/// spreads its load.</para>
/// <para>App stays a plain class, not an ITableEntity: the row is mapped here, so the API, the OpenAPI contract and
/// both front ends see the same type whichever store is behind it.</para>
/// <para>Ids are the highest plus one. Two concurrent adds can pick the same id; the second then fails on
/// AddEntityAsync's conflict instead of overwriting, which is the guarantee a sample needs.</para>
/// </remarks>
public class TableAppRepository(TableClient table) : IRepository<App>
{
    /// <summary>The table's name, and the key the API registers its <see cref="TableClient"/> under.</summary>
    public const string TableName = "apps";

    public const string Partition = "app";

    private const string DateFormat = "yyyy-MM-dd";

    public static string RowKey(int id) => id.ToString("D10", CultureInfo.InvariantCulture);

    public async Task<IReadOnlyList<App>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var apps = new List<App>();
        await foreach (var row in table.QueryAsync<TableEntity>($"PartitionKey eq '{Partition}'", cancellationToken: cancellationToken))
        {
            apps.Add(ToApp(row));
        }

        return apps;
    }

    public async Task<App?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var row = await table.GetEntityIfExistsAsync<TableEntity>(Partition, RowKey(id), cancellationToken: cancellationToken);
        return row.HasValue ? ToApp(row.Value!) : null;
    }

    public async Task<App> AddAsync(App entity, CancellationToken cancellationToken = default)
    {
        var highest = 0;
        await foreach (var row in table.QueryAsync<TableEntity>($"PartitionKey eq '{Partition}'", select: ["RowKey"], cancellationToken: cancellationToken))
        {
            highest = Math.Max(highest, int.Parse(row.RowKey, CultureInfo.InvariantCulture));
        }

        entity.Id = highest + 1;
        await table.AddEntityAsync(ToRow(entity), cancellationToken);
        return entity;
    }

    public async Task UpdateAsync(App entity, CancellationToken cancellationToken = default) =>
        await table.UpdateEntityAsync(ToRow(entity), ETag.All, TableUpdateMode.Replace, cancellationToken);

    // A missing row answers 404 without throwing, which matches EfRepository's "nothing to delete" no-op.
    public async Task DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        await table.DeleteEntityAsync(Partition, RowKey(id), cancellationToken: cancellationToken);

    private static TableEntity ToRow(App app) => new(Partition, RowKey(app.Id))
    {
        ["Name"] = app.Name,
        ["Quantity"] = app.Quantity,
        ["UpdatedOn"] = app.UpdatedOn.ToString(DateFormat, CultureInfo.InvariantCulture)
    };

    private static App ToApp(TableEntity row) => new()
    {
        Id = int.Parse(row.RowKey, CultureInfo.InvariantCulture),
        Name = row.GetString("Name"),
        Quantity = row.GetInt32("Quantity") ?? 0,
        UpdatedOn = DateOnly.ParseExact(row.GetString("UpdatedOn"), DateFormat, CultureInfo.InvariantCulture)
    };
}
