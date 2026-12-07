using Azure.Data.Tables;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenFeature;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// AddFeatureFlags (specs/feature-flags-openfeature.md, scope 2-3): OpenFeature in DI with the trace hook, the table
/// provider when a flag store is configured and the manifest-only provider when none is (F13).
/// </summary>
public sealed class FeatureFlagsWiringTests : IDisposable
{
    private const string Emulator =
        "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;TableEndpoint=http://127.0.0.1:10002/devstoreaccount1;";

    private readonly string _manifest = Path.Combine(Path.GetTempPath(), $"flags-{Guid.NewGuid():N}.json");

    public FeatureFlagsWiringTests() =>
        File.WriteAllText(_manifest, """[{ "key": "on-flag", "default": true }, { "key": "off-flag", "default": false }]""");

    public void Dispose() => File.Delete(_manifest);

    private IHost Host(params (string Key, string Value)[] settings)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection([new("Flags:Manifest", _manifest), .. settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))]);
        builder.AddFeatureFlags();
        return builder.Build();
    }

    [Fact]
    public void With_no_store_the_provider_is_the_manifest()
    {
        using var host = Host();

        host.Services.GetRequiredService<FeatureProvider>().ShouldBeOfType<ManifestFlagProvider>();
        FlagStore.Table(host.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()).ShouldBeNull();
    }

    [Fact]
    public void An_endpoint_and_a_table_name_are_the_store_in_Azure()
    {
        using var host = Host(("Flags:TableEndpoint", "https://stflags.table.core.windows.net/"), ("Flags:TableName", "flagsapp"));

        host.Services.GetRequiredService<FeatureProvider>().ShouldBeOfType<TableFlagProvider>();
        var table = host.Services.GetRequiredService<TableClient>();
        (table.Uri.Host, table.Name).ShouldBe(("stflags.table.core.windows.net", "flagsapp"));
    }

    [Fact]
    public void The_AppHosts_connection_string_is_the_store_on_Azurite()
    {
        using var host = Host(("ConnectionStrings:flags", Emulator));

        host.Services.GetRequiredService<FeatureProvider>().ShouldBeOfType<TableFlagProvider>();
        var table = host.Services.GetRequiredService<TableClient>();
        (table.AccountName, table.Name).ShouldBe(("devstoreaccount1", "flags"));
    }

    [Fact]
    public void An_endpoint_with_no_table_name_is_refused_at_startup()
    {
        Should.Throw<InvalidOperationException>(() => Host(("Flags:TableEndpoint", "https://stflags.table.core.windows.net/")))
            .Message.ShouldBe("Flags:TableEndpoint is set but Flags:TableName is not; set both, or neither to run on flags.json's defaults");
    }

    [Fact]
    public async Task A_flag_evaluates_through_the_feature_client()
    {
        using var host = Host();
        await host.StartAsync();

        var client = host.Services.GetRequiredService<IFeatureClient>();

        (await client.GetBooleanValueAsync("on-flag", false)).ShouldBeTrue();
        (await client.GetBooleanValueAsync("off-flag", true)).ShouldBeFalse();
        await host.StopAsync();
    }

    [Fact]
    public void A_missing_manifest_is_an_empty_one()
    {
        File.Delete(_manifest);
        using var host = Host();

        host.Services.GetRequiredService<FlagManifest>().Flags.ShouldBeEmpty();
    }
}
