using System.Collections.Concurrent;
using flagboard.data;
using flagboard.data.Repositories;

namespace flagboard.api.tests.Tables;

/// <summary>
/// The API suite's store under <c>dbProvider none</c>: TableAppRepository's behaviour (ids are the highest plus one,
/// rows in id order, a missing delete is a no-op) without Azurite, so the suite needs no Docker.
/// </summary>
public sealed class InMemoryAppRepository : IRepository<App>
{
    private readonly ConcurrentDictionary<int, App> _rows = new();
    private readonly Lock _adding = new();

    public Task<IReadOnlyList<App>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<App>>([.. _rows.Values.OrderBy(w => w.Id)]);

    public Task<App?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_rows.GetValueOrDefault(id));

    public Task<App> AddAsync(App entity, CancellationToken cancellationToken = default)
    {
        lock (_adding)
        {
            entity.Id = _rows.IsEmpty ? 1 : _rows.Keys.Max() + 1;
            _rows[entity.Id] = entity;
        }

        return Task.FromResult(entity);
    }

    public Task UpdateAsync(App entity, CancellationToken cancellationToken = default)
    {
        _rows[entity.Id] = entity;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        _rows.TryRemove(id, out _);
        return Task.CompletedTask;
    }
}
