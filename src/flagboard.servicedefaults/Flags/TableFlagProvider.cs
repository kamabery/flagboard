using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using OpenFeature;
using OpenFeature.Constant;
using OpenFeature.Model;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// The provider an app with a flag store uses (F2, F9): its environment's rows of its own table (PartitionKey =
/// environment, RowKey = flag key, an <c>Enabled</c> bool), read through its managed identity and cached for the TTL.
/// A missing row is the manifest default. A store error serves the manifest defaults for one TTL, logged once, and
/// never throws into a request.
/// </summary>
public sealed class TableFlagProvider(
    TableClient table, FlagManifest manifest, string environment, TimeProvider clock, ILogger<TableFlagProvider> logger, TimeSpan ttl)
    : FeatureProvider
{
    public const string EnabledColumn = "Enabled";

    private readonly SemaphoreSlim _refresh = new(1, 1);
    private Snapshot? _snapshot;

    public override Metadata GetMetadata() => new("table");

    public override async Task<ResolutionDetails<bool>> ResolveBooleanValueAsync(string flagKey, bool defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default)
    {
        var s = await CurrentAsync(cancellationToken);
        if (s.Values.TryGetValue(flagKey, out var stored)) return FlagResults.Value(flagKey, stored, Reason.Static);
        if (manifest.Default(flagKey) is not { } d) return FlagResults.NotFound(flagKey, defaultValue);
        return s.Error is null
            ? FlagResults.Value(flagKey, d, Reason.Default)
            : new ResolutionDetails<bool>(flagKey, d, ErrorType.General, Reason.Error, d ? "on" : "off", s.Error);
    }

    public override Task<ResolutionDetails<string>> ResolveStringValueAsync(string flagKey, string defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<int>> ResolveIntegerValueAsync(string flagKey, int defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<double>> ResolveDoubleValueAsync(string flagKey, double defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<Value>> ResolveStructureValueAsync(string flagKey, Value defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    private async Task<Snapshot> CurrentAsync(CancellationToken cancellationToken)
    {
        if (_snapshot is { } s && clock.GetUtcNow() < s.Expires) return s;
        await _refresh.WaitAsync(cancellationToken);
        try
        {
            if (_snapshot is { } fresh && clock.GetUtcNow() < fresh.Expires) return fresh;
            return _snapshot = await ReadAsync(cancellationToken);
        }
        finally { _refresh.Release(); }
    }

    private async Task<Snapshot> ReadAsync(CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, bool>(StringComparer.Ordinal);
        try
        {
            var filter = TableClient.CreateQueryFilter($"PartitionKey eq {environment}");
            await foreach (var row in table.QueryAsync<TableEntity>(filter, cancellationToken: cancellationToken))
                if (row.GetBoolean(EnabledColumn) is { } enabled) values[row.RowKey] = enabled;
            return new Snapshot(values, clock.GetUtcNow() + ttl, null);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            FlagLog.StoreUnreadable(logger, environment, table.Name ?? "?", ttl, e);
            return new Snapshot(new Dictionary<string, bool>(), clock.GetUtcNow() + ttl, e.Message);
        }
    }

    private sealed record Snapshot(IReadOnlyDictionary<string, bool> Values, DateTimeOffset Expires, string? Error);
}
