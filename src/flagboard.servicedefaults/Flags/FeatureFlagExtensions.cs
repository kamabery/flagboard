using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenFeature;
using OpenFeature.Hooks;
using flagboard.servicedefaults.Flags;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Feature flags on OpenFeature (specs/feature-flags-openfeature.md): an <see cref="IFeatureClient"/> in DI, every
/// evaluation recorded on the current span as a <c>feature_flag.evaluation</c> event (TraceEnricherHook).
/// </summary>
public static class FeatureFlagExtensions
{
    /// <summary>
    /// Registers OpenFeature with the table provider when a flag store is configured (see <see cref="FlagStore"/>), else
    /// flags.json's defaults. <c>Flags:Environment</c> (default <c>dev</c>) picks the rows; <c>Flags:TtlSeconds</c>
    /// (default 30) how long they are cached.
    /// </summary>
    public static TBuilder AddFeatureFlags<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var configuration = builder.Configuration;
        var manifest = FlagManifest.Load(configuration);
        var table = FlagStore.Table(configuration);
        var services = builder.Services;

        services.AddSingleton(manifest);
        services.TryAddSingleton(TimeProvider.System);
        if (table is null)
        {
            services.AddSingleton<FeatureProvider>(new ManifestFlagProvider(manifest));
        }
        else
        {
            var environment = configuration["Flags:Environment"] is { Length: > 0 } e ? e : "dev";
            var ttl = TimeSpan.FromSeconds(int.TryParse(configuration["Flags:TtlSeconds"], out var s) ? s : 30);
            services.AddSingleton(table);
            services.AddSingleton<FeatureProvider>(sp => new TableFlagProvider(table, manifest, environment,
                sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILogger<TableFlagProvider>>(), ttl));
        }

        services.AddOpenFeature(openFeature => openFeature
            .AddHostedFeatureLifecycle()
            .AddHook<TraceEnricherHook>()
            .AddProvider(sp => sp.GetRequiredService<FeatureProvider>()));
        return builder;
    }
}
