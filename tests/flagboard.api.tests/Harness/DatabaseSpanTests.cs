using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Trace;
using flagboard.api.Startup;
using flagboard.api.tests.Infrastructure;
using flagboard.data;

namespace flagboard.api.tests.Harness;

/// <summary>
/// A slow query shows up as a database dependency under its request: the Aspire EF integrations
/// add their provider's activity source to the tracer that AddServiceDefaults builds.
/// </summary>
/// <remarks>
/// <para>Nothing connects. An activity is started on the provider's source by name and the test
/// checks it reached the tracing pipeline; a capturing processor, not
/// <see cref="ActivitySource.HasListeners"/>, because listeners are process-wide and another test's
/// host would answer for this one.</para>
/// <para>SQLite has no case: it gets no database spans (the EF Core instrumentation is still beta).</para>
/// </remarks>
[Trait(TestCategories.Category, TestCategories.Unit)]
public sealed class DatabaseSpanTests
{


    // The table store: Azure Core's HTTP span for each call, tagged az.namespace=Microsoft.Tables, which is how the
    // Azure Monitor distro reports it too. The table client's own operation span comes with it.
    [Fact]
    public void Tables_CallSpans_ReachTheTracer() =>
        Reaches(DatabaseProvider.None, "Azure.Core.Http", "UseDevelopmentStorage=true").ShouldBeTrue();

    [Fact]
    public void Tables_OperationSpans_ReachTheTracer() =>
        Reaches(DatabaseProvider.None, "Azure.Data.Tables.TableClient", "UseDevelopmentStorage=true").ShouldBeTrue();

    private static bool Reaches(string provider, string sourceName, string connection = "Server=localhost;Database=appdb")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // No exporter: the processor below is the only reader.
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = null,
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null,
            [DatabaseProvider.ConfigurationKey] = provider,
            [$"ConnectionStrings:{DatabaseProvider.ConnectionName}"] = connection,
        });

        builder.AddServiceDefaults();
        builder.ConfigurePersistenceBuilder();

        var processor = new CapturingActivityProcessor();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(processor));

        using var services = builder.Services.BuildServiceProvider();
        _ = services.GetRequiredService<TracerProvider>();

        var name = $"probe-{Guid.NewGuid():N}";
        using (var source = new ActivitySource(sourceName))
        {
            source.StartActivity(name)?.Stop();
        }

        return processor.Activities.Any(activity => activity.OperationName == name);
    }
}
