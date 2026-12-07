using OpenFeature;
using OpenFeature.Constant;
using OpenFeature.Model;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// The provider with no flag store (F13: <c>Flags:TableEndpoint</c> unset): every flag is its manifest default.
/// </summary>
public sealed class ManifestFlagProvider(FlagManifest manifest) : FeatureProvider
{
    public override Metadata GetMetadata() => new("manifest");

    public override Task<ResolutionDetails<bool>> ResolveBooleanValueAsync(string flagKey, bool defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) =>
        Task.FromResult(manifest.Default(flagKey) is { } d ? FlagResults.Value(flagKey, d, Reason.Default) : FlagResults.NotFound(flagKey, defaultValue));

    public override Task<ResolutionDetails<string>> ResolveStringValueAsync(string flagKey, string defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<int>> ResolveIntegerValueAsync(string flagKey, int defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<double>> ResolveDoubleValueAsync(string flagKey, double defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);

    public override Task<ResolutionDetails<Value>> ResolveStructureValueAsync(string flagKey, Value defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => FlagResults.TypeMismatch(flagKey, defaultValue);
}
