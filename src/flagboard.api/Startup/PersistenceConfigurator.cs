using Azure.Data.Tables;
using Azure.Identity;
using OpenTelemetry.Trace;
using flagboard.data;
using flagboard.data.Repositories;

namespace flagboard.api.Startup;

/// <summary>
/// Wires the DbContext, the generic repository and the startup-time schema/seed step.
/// </summary>
/// <remarks>
/// <para>Three providers are wired rather than one. The AppHost reads the same
/// <see cref="DatabaseProvider.ConfigurationKey"/> value to decide which container to start and
/// forwards it here as Database__Provider, so the container and the EF provider cannot disagree.
/// Every branch compiles and every branch runs here; the dbProvider scaffolding parameter
/// collapses this to whichever one was asked for and prunes the other migrations projects with
/// it.</para>
/// <para>The Aspire client integrations are used rather than a plain AddDbContext. They resolve the
/// connection string the AppHost injects under ConnectionStrings:appdb, and they also register
/// an EF health check (so the api resource reports unhealthy when the database is down rather than
/// throwing on the first request), EF and ADO OpenTelemetry spans that appear under the api's
/// requests in the dashboard's trace view, and retry-on-transient-failure.</para>
/// </remarks>
public static class PersistenceConfigurator
{
    public static IHostApplicationBuilder ConfigurePersistenceBuilder(this IHostApplicationBuilder builder)
    {
        var provider = builder.Configuration[DatabaseProvider.ConfigurationKey] ?? DatabaseProvider.Default;

        if (DatabaseProvider.IsNone(provider))
        {
            // No SQL database: the Apps live in an Azure Table. The same appdb connection name as the SQL
            // providers, holding Azurite's connection string under the AppHost or the account's table endpoint when
            // deployed (signed in as the app's managed identity). Keyed, because the flag registrar takes the
            // unkeyed TableClient and must never be handed this one.
            var connection = builder.Configuration.GetConnectionString(DatabaseProvider.ConnectionName)
                ?? "UseDevelopmentStorage=true";
            var table = connection.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? new TableClient(new Uri(connection), TableAppRepository.TableName, new DefaultAzureCredential())
                : new TableClient(connection, TableAppRepository.TableName);
            builder.Services.AddKeyedSingleton(TableAppRepository.TableName, table);
            builder.Services.AddScoped<IRepository<App>>(sp =>
                new TableAppRepository(sp.GetRequiredKeyedService<TableClient>(TableAppRepository.TableName)));

            // A table read's dependency span, as EF Core's instrumentation gives the sqlite branch one: the Azure
            // SDK's own sources, behind its opt-in switch. Each call is a Client span tagged
            // az.namespace=Microsoft.Tables - the Azure Monitor distro turns the same sources on in Azure.
            AppContext.SetSwitch("Azure.Experimental.EnableActivitySource", true);
            builder.Services.ConfigureOpenTelemetryTracerProvider(
                tracing => tracing.AddSource("Azure.Data.Tables.*", "Azure.Core.Http"));
            return builder;
        }

        // Each provider is its own conditional region rather than one if/else chain. The regions are
        // mutually exclusive at run time, so this workspace behaves exactly as a chain would; a
        // scaffold keeps only the provider it asked for and the other regions are removed outright.




        return builder;
    }

    /// <summary>
    /// Brings the schema up to date and seeds it. Development only.
    /// </summary>
    /// <remarks>
    /// <para>Migrating on startup is right for a scaffold and wrong for production - concurrent
    /// instances would race, and a schema change would deploy itself unreviewed. Hence the
    /// Development gate; a real deployment runs `dotnet ef database update` from its pipeline.</para>
    /// <para>The GetMigrations branch is load-bearing, not defensive. Migrations live in the
    /// provider-specific assemblies named on <see cref="DatabaseProvider"/>, so a context configured
    /// for a provider that has none finds none - which is exactly what the test suite's in-memory
    /// SQLite override lands on, and is what lets `dotnet test` keep working with no Docker.
    /// Building the schema from the model is the correct behaviour in that case, so this needs no
    /// test-awareness to express.</para>
    /// </remarks>
    public static async Task<WebApplication> InitializeDatabaseAsync(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return app;
        }

        await using var scope = app.Services.CreateAsyncScope();

        // No schema to migrate: the table is made if missing (Azurite starts empty; in Azure the IaC owns it), then
        // seeded through the repository by the same staleness rule.
        if (DatabaseProvider.IsNone(app.Configuration[DatabaseProvider.ConfigurationKey] ?? DatabaseProvider.Default))
        {
            await app.Services.GetRequiredKeyedService<TableClient>(TableAppRepository.TableName).CreateIfNotExistsAsync();
            await AppSeeder.SeedAsync(scope.ServiceProvider.GetRequiredService<IRepository<App>>());
            return app;
        }


        return app;
    }
}
