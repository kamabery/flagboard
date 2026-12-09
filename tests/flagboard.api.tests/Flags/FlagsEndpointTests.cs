using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenFeature;
using flagboard.api.tests.Infrastructure;
using flagboard.data;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// /api/flags (F7: the UI's flags, evaluated on the server) and the sample flag, apps.low-stock-filter, which every
/// scaffold carries to show the pattern once: a manifest entry, a server check, a UI check and a test each way.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class FlagsEndpointTests : IAsyncLifetime
{
    private const string Sample = "apps.low-stock-filter";

    private readonly ApiFactory _factory = new();

    public async Task InitializeAsync()
    {
        _ = _factory.CreateClient();
        await _factory.WithAppsAsync(async apps =>
        {
            await apps.AddAsync(new App { Name = "flag-low", Quantity = 1, UpdatedOn = DateOnly.FromDateTime(DateTime.UtcNow) });
            await apps.AddAsync(new App { Name = "flag-high", Quantity = 20, UpdatedOn = DateOnly.FromDateTime(DateTime.UtcNow) });
        });
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>The API with its flags served by <paramref name="provider"/> rather than flags.json's defaults.</summary>
    private WebApplicationFactory<Program> With(FeatureProvider provider, bool signIn = false) =>
        _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<FeatureProvider>();
            services.AddSingleton(provider);
            if (signIn)
            {
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ClaimsAuthHandler>(ClaimsAuthHandler.SchemeName, null);
                services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = ClaimsAuthHandler.SchemeName);
            }
        }));

    private static ManifestFlagProvider SampleOn() => new(FlagManifest.Parse($$"""[{ "key": "{{Sample}}", "default": true }]"""));

    private static async Task<List<string>> NamesAsync(HttpClient client, string url) =>
        (await client.GetFromJsonAsync<List<App>>(url))!.Select(w => w.Name).ToList();

    [Fact]
    public async Task The_scaffolds_flags_json_declares_the_sample_off()
    {
        var manifest = FlagManifest.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, FlagManifest.FileName)));

        manifest.Default(Sample).ShouldBe(false);
    }

    /// <summary>
    /// The API serving a manifest of the sample alone, so the test below names every key it should get back however many
    /// flags the app's own flags.json has grown (J-052 added flag-grid).
    /// </summary>
    private static WebApplicationFactory<Program> SampleOnlyManifest(WebApplicationFactory<Program> host) =>
        host.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<FlagManifest>();
            services.AddSingleton(FlagManifest.Parse($$"""[{ "key": "{{Sample}}", "default": false }]"""));
        }));

    [Fact]
    public async Task Flags_returns_every_manifest_key_evaluated_on_the_server()
    {
        var off = await SampleOnlyManifest(_factory).CreateClient().GetFromJsonAsync<Dictionary<string, bool>>("/flags");
        var on = await SampleOnlyManifest(With(SampleOn())).CreateClient().GetFromJsonAsync<Dictionary<string, bool>>("/flags");

        // Every key of flags.json: the sample and, since J-051, apps-list (off in both, its default).
        off.ShouldBe(new Dictionary<string, bool> { [Sample] = false, ["apps-list"] = false });
        on.ShouldBe(new Dictionary<string, bool> { [Sample] = true, ["apps-list"] = false });
    }

    [Fact]
    public async Task With_the_sample_off_lowStockOnly_is_ignored()
    {
        var names = await NamesAsync(_factory.CreateClient(), "/Apps?lowStockOnly=true");

        names.ShouldContain("flag-low");
        names.ShouldContain("flag-high");
    }

    [Fact]
    public async Task With_the_sample_on_lowStockOnly_returns_only_low_stock()
    {
        var client = With(SampleOn()).CreateClient();

        var filtered = await client.GetFromJsonAsync<List<App>>("/Apps?lowStockOnly=true");
        var all = await NamesAsync(client, "/Apps");

        filtered!.Select(w => w.Name).ShouldContain("flag-low");
        filtered.Select(w => w.Name).ShouldNotContain("flag-high");
        filtered.ShouldAllBe(w => w.IsLowStock);
        all.ShouldContain("flag-high");
    }

    [Fact]
    public async Task A_signed_in_callers_enduser_id_is_the_targeting_key()
    {
        var provider = new CapturingFlagProvider();
        var client = With(provider, signIn: true).CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/flags");
        request.Headers.Add(ClaimsAuthHandler.ClaimsHeader, "oid=6a1f0c4e-2b7d-4e8a-9f3c-1d2e3f4a5b6c");

        (await client.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.OK);

        provider.Contexts.ShouldContain(c => c != null && c.TargetingKey == "6a1f0c4e-2b7d-4e8a-9f3c-1d2e3f4a5b6c");
    }
}
