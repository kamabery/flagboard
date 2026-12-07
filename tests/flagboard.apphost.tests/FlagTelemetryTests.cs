using System.IO.Compression;
using System.Text.Json;

namespace flagboard.apphost.tests;

/// <summary>
/// Every flag evaluation is on the request's span (F11c), as the OpenFeature TraceEnricherHook records it: a
/// <c>feature_flag.evaluation</c> event with the key and the value. ai-factory's SRE agent reads the same fields from
/// Application Insights (roadmap 28 step 3).
/// </summary>
/// <remarks>
/// Read from <c>aspire export</c>, which writes the spans as OTLP JSON: <c>aspire otel traces</c> prints no span events.
/// </remarks>
[Collection(AppHostCollection.Name)]
[Trait("Category", "AppHost")]
public sealed class FlagTelemetryTests(AppHostFixture app)
{
    [Fact]
    public async Task A_flag_read_puts_its_evaluation_on_the_request_span()
    {
        (await app.Api.GetAsync("/Apps?lowStockOnly=true")).EnsureSuccessStatusCode();

        var evaluation = await EvaluationAsync("apps.low-stock-filter");

        evaluation["feature_flag.result.value"].ShouldBe("false");
        evaluation["feature_flag.result.variant"].ShouldBe("off");
        evaluation["feature_flag.provider.name"].ShouldBe("table");
    }

    /// <summary>The attributes of the first evaluation event of <paramref name="key"/>, polled for: export is batched.</summary>
    private async Task<Dictionary<string, string>> EvaluationAsync(string key)
    {
        var zip = Path.Combine(Path.GetTempPath(), $"apphost-export-{Guid.NewGuid():N}.zip");
        try
        {
            for (var attempt = 0; attempt < 30; attempt++)
            {
                await app.Cli.RunAsync(TimeSpan.FromMinutes(1), "export", "api", "-o", zip);
                using (var archive = ZipFile.OpenRead(zip))
                // No traces exported yet is "not yet", like no matching event: a store whose startup makes no spans
                // (dbProvider none) can be read before the first batch lands.
                if (archive.GetEntry("traces/api.json") is { } entry)
                using (var stream = entry.Open())
                {
                    var found = Events(JsonDocument.Parse(stream).RootElement)
                        .Select(Attributes)
                        .FirstOrDefault(a => a.GetValueOrDefault("feature_flag.key") == key);
                    if (found is not null) return found;
                }

                File.Delete(zip);
                await Task.Delay(TimeSpan.FromSeconds(2));
            }

            throw new ShouldAssertException($"No feature_flag.evaluation event for {key} in 60 s.");
        }
        finally
        {
            File.Delete(zip);
        }
    }

    private static IEnumerable<JsonElement> Events(JsonElement node) => node.ValueKind switch
    {
        JsonValueKind.Object when node.TryGetProperty("name", out var n) && n.GetString() == "feature_flag.evaluation" => [node],
        JsonValueKind.Object => node.EnumerateObject().SelectMany(p => Events(p.Value)),
        JsonValueKind.Array => node.EnumerateArray().SelectMany(Events),
        _ => [],
    };

    private static Dictionary<string, string> Attributes(JsonElement evaluation) =>
        evaluation.GetProperty("attributes").EnumerateArray().ToDictionary(
            a => a.GetProperty("key").GetString()!,
            a => a.GetProperty("value").EnumerateObject().First().Value.ToString());
}
