using Azure.Data.Tables;
using flagboard.api.Services;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.Startup;

/// <summary>
/// The apps list's reader (J-051) over the flag store's whole account (<see cref="FlagStore.Account"/>), keyed
/// <see cref="FlagStore.ConnectionName"/> so it is never confused with the sample's <c>appdb</c> table. No store
/// configured (a manifest-only preview): no account is registered, and the list is empty.
/// </summary>
public static class RegisteredAppsConfigurator
{
    public static IHostApplicationBuilder ConfigureRegisteredAppsBuilder(this IHostApplicationBuilder builder)
    {
        if (FlagStore.Account(builder.Configuration) is { } account)
            builder.Services.AddKeyedSingleton(FlagStore.ConnectionName, account);

        builder.Services.AddSingleton(sp => new RegisteredAppsReader(sp.GetKeyedService<TableServiceClient>(FlagStore.ConnectionName)));
        return builder;
    }
}
