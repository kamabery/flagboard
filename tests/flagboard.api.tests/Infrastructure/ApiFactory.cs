using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Azure.Data.Tables;
using NSubstitute;
using flagboard.api.tests.Tables;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using flagboard.data;
using flagboard.data.Repositories;

namespace flagboard.api.tests.Infrastructure;

/// <summary>
/// Hosts the real flagboard.api against an in-memory store, so the API suite still runs with no Docker: in-memory
/// SQLite for the EF providers, an in-memory repository for <c>dbProvider none</c> (an Azure Table when deployed).
/// </summary>
/// <remarks>
/// <para>Two overrides are needed and the order matters. The Aspire client integration throws at
/// registration when ConnectionStrings:appdb is absent - before ConfigureTestServices ever
/// runs - so a placeholder has to be in configuration first. Nothing ever connects to it; the
/// store's registration is replaced below.</para>
/// <para>The SQLite connection is held open for the lifetime of the factory on purpose: an in-memory
/// SQLite database exists only while at least one connection to it is open, so letting EF open and
/// close per operation would discard the schema and the seed between requests.</para>
/// <para>Nothing here tells the application it is under test. The app's startup step applies
/// migrations when the configured provider has them and builds the schema from the model when it
/// does not; the migrations live in provider-specific assemblies, so a SQLite context finds none
/// and lands on the second path by itself. See PersistenceConfigurator.InitializeDatabaseAsync.</para>
/// <para>Each store is a runtime guard inside a scaffolding conditional, as in the AppHost: this workspace runs the
/// EF one (its default provider is postgres), and a scaffold keeps only the one it asked for.</para>
/// </remarks>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    // One per factory, like the SQLite connection: a host derived with WithWebHostBuilder serves the same rows.
    private readonly InMemoryAppRepository _apps = new();

    /// <summary>
    /// Runs <paramref name="action"/> against the same store the API is serving from.
    /// </summary>
    public async Task WithAppsAsync(Func<IRepository<App>, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();

        await action(scope.ServiceProvider.GetRequiredService<IRepository<App>>());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (DatabaseProvider.IsNone(DatabaseProvider.Default))
        {
            // A connection string the table client parses; nothing connects, because the startup step's table and
            // the repository are replaced below.
            builder.UseSetting("ConnectionStrings:appdb", "UseDevelopmentStorage=true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAllKeyed<TableClient>(TableAppRepository.TableName);
                services.AddKeyedSingleton(TableAppRepository.TableName, Substitute.For<TableClient>());
                services.RemoveAll<IRepository<App>>();
                services.AddSingleton<IRepository<App>>(_apps);
            });
            return;
        }

    }

}
