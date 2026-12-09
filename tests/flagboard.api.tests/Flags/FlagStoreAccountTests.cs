using Microsoft.Extensions.Configuration;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// <see cref="FlagStore.Account"/> (J-051): the flag store's whole account, from the same settings as its table, so the
/// apps list reads the flag store and never the sample's <c>appdb</c> account.
/// </summary>
public sealed class FlagStoreAccountTests
{
    private static IConfiguration Config(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value))).Build();

    [Fact]
    public void No_store_is_no_account() => FlagStore.Account(Config()).ShouldBeNull();

    [Fact]
    public void The_table_endpoint_is_the_account_and_needs_no_table_name()
    {
        var account = FlagStore.Account(Config(("Flags:TableEndpoint", "https://flagstore.table.core.windows.net/")));

        account.ShouldNotBeNull().Uri.Host.ShouldBe("flagstore.table.core.windows.net");
    }

    [Fact]
    public void An_emulator_connection_string_is_its_account()
    {
        var account = FlagStore.Account(Config(("ConnectionStrings:flags", "UseDevelopmentStorage=true")));

        account.ShouldNotBeNull().AccountName.ShouldBe("devstoreaccount1");
    }

    [Fact]
    public void A_connection_that_is_an_endpoint_is_the_account()
    {
        var account = FlagStore.Account(Config(("ConnectionStrings:flags", "https://other.table.core.windows.net/")));

        account.ShouldNotBeNull().Uri.Host.ShouldBe("other.table.core.windows.net");
    }
}
