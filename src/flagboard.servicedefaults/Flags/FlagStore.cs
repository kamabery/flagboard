using Azure.Data.Tables;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// Where an app's flag values live (F9, F13): its own table, from <c>Flags:TableEndpoint</c> + <c>Flags:TableName</c>
/// (deployed, signed in as the app's managed identity) or the AppHost's <c>ConnectionStrings:flags</c> (Azurite, when
/// the run opts in with Flags:Store=azurite). Neither set: no store, and flags.json's defaults are the values.
/// </summary>
public static class FlagStore
{
    public const string ConnectionName = "flags";

    public const string DefaultTableName = "flags";

    /// <summary>The configured table, or null when there is no store; an endpoint without a table name is refused.</summary>
    public static TableClient? Table(IConfiguration configuration)
    {
        var name = configuration["Flags:TableName"];
        if (configuration["Flags:TableEndpoint"] is { Length: > 0 } endpoint)
        {
            if (string.IsNullOrEmpty(name))
                throw new InvalidOperationException("Flags:TableEndpoint is set but Flags:TableName is not; set both, or neither to run on flags.json's defaults");
            return new TableClient(new Uri(endpoint), name, new DefaultAzureCredential());
        }

        if (configuration.GetConnectionString(ConnectionName) is not { Length: > 0 } connection) return null;
        name = string.IsNullOrEmpty(name) ? DefaultTableName : name;
        return connection.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new TableClient(new Uri(connection), name, new DefaultAzureCredential())
            : new TableClient(connection, name);
    }

    /// <summary>
    /// The flag store's whole account (J-051, the apps list: every table in it is an app), or null when there is no
    /// store. The same settings as <see cref="Table"/>: <c>Flags:TableEndpoint</c> is the account's table endpoint, so
    /// no table name is needed; else <c>ConnectionStrings:flags</c>. Never the sample's <c>appdb</c> account.
    /// </summary>
    public static TableServiceClient? Account(IConfiguration configuration)
    {
        if (configuration["Flags:TableEndpoint"] is { Length: > 0 } endpoint)
            return new TableServiceClient(new Uri(endpoint), new DefaultAzureCredential());

        if (configuration.GetConnectionString(ConnectionName) is not { Length: > 0 } connection) return null;
        return connection.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new TableServiceClient(new Uri(connection), new DefaultAzureCredential())
            : new TableServiceClient(connection);
    }

    /// <summary>
    /// The store is the AppHost's emulator: a connection string with a key, not an endpoint. Only there does register
    /// create the table; in Azure, flagboard's Terraform owns it.
    /// </summary>
    public static bool IsEmulator(IConfiguration configuration) =>
        string.IsNullOrEmpty(configuration["Flags:TableEndpoint"])
        && configuration.GetConnectionString(ConnectionName) is { Length: > 0 } c
        && !c.StartsWith("http", StringComparison.OrdinalIgnoreCase);
}
