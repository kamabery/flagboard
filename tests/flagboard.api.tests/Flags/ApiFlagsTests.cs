using Microsoft.Extensions.DependencyInjection;
using OpenFeature;
using flagboard.api.tests.Infrastructure;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>The API reads flags through OpenFeature, and its build carries the scaffold's flags.json.</summary>
public sealed class ApiFlagsTests : IDisposable
{
    private readonly ApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task The_API_has_a_feature_client_on_flags_jsons_defaults_with_no_store()
    {
        _ = _factory.CreateClient();
        // IFeatureClient is scoped, one per request, as a controller gets it.
        using var scope = _factory.Services.CreateScope();

        scope.ServiceProvider.GetRequiredService<FeatureProvider>().ShouldBeOfType<ManifestFlagProvider>();
        (await scope.ServiceProvider.GetRequiredService<IFeatureClient>().GetBooleanValueAsync("not-declared", true)).ShouldBeTrue();
    }

    [Fact]
    public void The_scaffolds_flags_json_is_copied_beside_the_API()
    {
        var manifest = Path.Combine(AppContext.BaseDirectory, FlagManifest.FileName);

        File.Exists(manifest).ShouldBeTrue();
        Should.NotThrow(() => FlagManifest.Parse(File.ReadAllText(manifest)));
    }
}
