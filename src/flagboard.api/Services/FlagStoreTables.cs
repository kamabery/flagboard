using Azure.Data.Tables;

namespace flagboard.api.Services;

/// <summary>
/// Every app's table in the central flag store (docs/PRODUCT.md): one table per registered app, named after it, in the
/// same storage account as flagboard's own flags. Flagboard reads them with its account-wide Table Data Reader grant
/// (IaC/flags.tf).
/// </summary>
public interface IFlagStoreTables
{
    /// <summary>The table named <paramref name="name"/>, or null when no flag store is connected (manifest-only).</summary>
    /// <remarks>The caller validates <paramref name="name"/> as a table name first; this makes no storage call.</remarks>
    TableClient? Table(string name);
}

/// <summary>The flag store's account, when there is one; see <see cref="Startup.FlagStoreConfigurator"/>.</summary>
public sealed class FlagStoreTables(TableServiceClient? account) : IFlagStoreTables
{
    public TableClient? Table(string name) => account?.GetTableClient(name);
}
