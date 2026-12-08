using System.Net;
using System.Text.Json;
using static flagboard.apphost.tests.OtelJson;

namespace flagboard.apphost.tests;

/// <summary>
/// The API's telemetry, read back from Aspire's dashboard: what Application Insights receives once
/// deployed, proven before a branch leaves the machine.
/// </summary>
/// <remarks>
/// The read is a miss: "App found" is logged at Debug, below the default level, while "App not
/// found" is Information. A miss still queries the database and still runs under the entity scope.
/// </remarks>
[Collection(AppHostCollection.Name)]
[Trait("Category", "AppHost")]
public sealed class ApiTelemetryTests(AppHostFixture app)
{
    private const int MissingId = 987654;

    [Fact]
    public async Task A_read_is_one_trace_with_its_entity_and_a_database_span()
    {
        var trace = await ReadMissAsync();

        var server = Spans(trace).Single(s => s.GetProperty("kind").GetString() == "Server");
        Attribute(server, "entity.type").ShouldNotBeNullOrEmpty();
        Attribute(server, "entity.id").ShouldBe(MissingId.ToString());
        Spans(trace).ShouldContain(
            s => s.GetProperty("kind").GetString() == "Client" && IsDatabase(s),
            "The read must carry a database span under the same trace.");
    }

    [Fact]
    public async Task A_read_logs_under_its_trace_with_the_entity_id()
    {
        var trace = await ReadMissAsync();
        var traceId = trace.GetProperty("traceId").GetString()!;

        var logs = await app.Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "logs", "api", "--trace-id", traceId);

        logs.EnumerateArray().ShouldContain(
            l => l.GetProperty("message").GetString() == "App not found"
                 && Attribute(l, "entity.id") == MissingId.ToString(),
            $"Trace {traceId} has no 'App not found' log carrying entity.id.");
    }

    [Fact]
    public async Task Health_and_alive_are_never_traced()
    {
        // The AppHost's health check polls /health, and the container apps' probes hit /alive.
        (await app.Api.GetAsync("/alive")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await app.Api.GetAsync("/health")).StatusCode.ShouldBe(HttpStatusCode.OK);
        await ReadMissAsync(); // a later trace, so the dashboard has caught up with the two above

        var traces = await app.Cli.JsonAsync(TimeSpan.FromMinutes(1), "otel", "traces", "api", "-n", "500");

        traces.EnumerateArray().SelectMany(Spans).ShouldNotContain(
            s => (Attribute(s, "url.path") ?? "").StartsWith("/health") || (Attribute(s, "url.path") ?? "").StartsWith("/alive"));
    }

    private async Task<JsonElement> ReadMissAsync()
    {
        var path = $"/Apps/{MissingId}";
        (await app.Api.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        return await app.TraceAsync("api", t => Spans(t).Any(s => Attribute(s, "url.path") == path));
    }
}
