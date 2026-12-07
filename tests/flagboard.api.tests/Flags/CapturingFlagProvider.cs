using OpenFeature;
using OpenFeature.Constant;
using OpenFeature.Model;

namespace flagboard.api.tests.Flags;

/// <summary>A provider that answers every boolean with its default and keeps each evaluation's context.</summary>
internal sealed class CapturingFlagProvider : FeatureProvider
{
    public List<EvaluationContext?> Contexts { get; } = [];

    public override Metadata GetMetadata() => new("capturing");

    public override Task<ResolutionDetails<bool>> ResolveBooleanValueAsync(string flagKey, bool defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default)
    {
        Contexts.Add(context);
        return Task.FromResult(new ResolutionDetails<bool>(flagKey, defaultValue, ErrorType.None, Reason.Default));
    }

    public override Task<ResolutionDetails<string>> ResolveStringValueAsync(string flagKey, string defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public override Task<ResolutionDetails<int>> ResolveIntegerValueAsync(string flagKey, int defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public override Task<ResolutionDetails<double>> ResolveDoubleValueAsync(string flagKey, double defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public override Task<ResolutionDetails<Value>> ResolveStructureValueAsync(string flagKey, Value defaultValue,
        EvaluationContext? context = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
