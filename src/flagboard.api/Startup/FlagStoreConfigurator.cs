using Azure.Data.Tables;
using Azure.Identity;
using flagboard.api.Services;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Startup;

/// <summary>
/// The central flag store's account, for reading other apps' tables (the flag grid, J-052). It is the account that holds
/// flagboard's own flag table, found the same way <see cref="FlagStore"/> finds that table: <c>Flags:TableEndpoint</c>
/// (deployed, signed in as the app's managed identity) or the AppHost's <c>ConnectionStrings:flags</c> (Azurite). Neither
/// set: no account, and <see cref="IFlagStoreTables.Table"/> answers null.
/// </summary>
public static class FlagStoreConfigurator
{
    public static IHostApplicationBuilder ConfigureFlagStoreBuilder(this IHostApplicationBuilder builder)
    {
        var account = Account(builder.Configuration);
        builder.Services.AddSingleton<IFlagStoreTables>(new FlagStoreTables(account));
        return builder;
    }

    private static TableServiceClient? Account(IConfiguration configuration)
    {
        if (configuration["Flags:TableEndpoint"] is { Length: > 0 } endpoint)
            return new TableServiceClient(new Uri(endpoint), new DefaultAzureCredential());

        if (configuration.GetConnectionString(FlagStore.ConnectionName) is not { Length: > 0 } connection) return null;
        return connection.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new TableServiceClient(new Uri(connection), new DefaultAzureCredential())
            : new TableServiceClient(connection);
    }
}
