using flagboard.data.Repositories;

namespace flagboard.data;

/// <summary>
/// Puts five rows in the table so both front ends have something to render.
/// </summary>
/// <remarks>
/// The container carries a data volume, so rows outlive a restart and a naive "seed when empty"
/// check would keep serving whatever <see cref="App.UpdatedOn"/> dates were current the first
/// time the volume was created. A machine left alone over a weekend would then show a sample that
/// claims it was last touched last Tuesday. So the check is staleness, not emptiness: if the newest
/// row predates today, the table is rewritten.
/// </remarks>
public static class AppSeeder
{
    private static readonly string[] Names =
    [
        "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliett"
    ];


    /// <summary>
    /// The same rule through the repository, for a store with no DbContext (Database:Provider=none, an Azure Table).
    /// </summary>
    public static async Task SeedAsync(IRepository<App> apps, CancellationToken cancellationToken = default)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var existing = await apps.GetAllAsync(cancellationToken);

        if (existing.Count > 0 && existing.Max(w => w.UpdatedOn) >= today)
        {
            return;
        }

        foreach (var app in existing)
        {
            await apps.DeleteAsync(app.Id, cancellationToken);
        }

        foreach (var app in Sample(today))
        {
            await apps.AddAsync(app, cancellationToken);
        }
    }

    private static IEnumerable<App> Sample(DateOnly today) =>
        Enumerable.Range(0, 5).Select(index => new App
        {
            Name = Names[index],
            Quantity = Random.Shared.Next(0, 25),
            UpdatedOn = today.AddDays(-index)
        });
}
