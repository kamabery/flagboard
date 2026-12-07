using System.Text.Json;

namespace flagboard.apphost.tests;

/// <summary>
/// One AppHost for the whole run: <c>aspire start --isolated</c> (random ports, so it does not
/// collide with an <c>aspire run</c> already up), wait for the API, and stop it at the end.
/// </summary>
public sealed class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan Slow = TimeSpan.FromMinutes(10);

    // Events:Enabled is off by default so that `aspire run` starts no event store nobody asked for.
    // The test turns it on: the AppHost reads its configuration from the environment, and where there
    // is no events slice, nothing reads the setting. Flags:Store is the same: manifest-only by default,
    // so a sqlite scaffold needs no Docker; the test runs the flag store on Azurite.
    internal AspireCli Cli { get; } = new(FindAppHost(), new Dictionary<string, string>
    {
        ["Events__Enabled"] = "true",
        ["Flags__Store"] = "azurite",
    });

    public HttpClient Api { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Cli.JsonAsync(Slow, "start", "--isolated");
        await WaitAsync("api");
        Api = new HttpClient { BaseAddress = await OriginOfAsync("api") };
    }

    /// <summary>
    /// Waits for a resource to be healthy. Longer than the CLI's 120 s default: a cold SQL Server 2025
    /// container takes more than that.
    /// </summary>
    internal Task WaitAsync(string resource) => Cli.RunAsync(Slow, "wait", resource, "--timeout", "600");

    public async Task DisposeAsync()
    {
        Api?.Dispose();
        await Cli.RunAsync(TimeSpan.FromMinutes(2), "stop");
    }

    internal async Task<Uri> OriginOfAsync(string resource)
    {
        var described = await Cli.JsonAsync(TimeSpan.FromMinutes(1), "describe", resource);
        var url = described.GetProperty("resources")[0].GetProperty("urls")
            .EnumerateArray()
            .Select(u => new Uri(u.GetProperty("url").GetString()!))
            .First(u => u.Scheme == Uri.UriSchemeHttp);
        return new Uri(url.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>Polls until the dashboard has a trace matching <paramref name="match"/>: export is batched.</summary>
    internal async Task<JsonElement> TraceAsync(string resource, Func<JsonElement, bool> match)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var traces = await Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "traces", resource, "-n", "200");
            foreach (var trace in traces.EnumerateArray())
            {
                if (match(trace))
                {
                    return trace;
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        throw new ShouldAssertException($"No {resource} trace matched in 60 s.");
    }

    private static string FindAppHost()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".aspire", "apphost.cs");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new FileNotFoundException("No .aspire/apphost.cs above the test output directory.");
    }
}
