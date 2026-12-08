using System.Net;
using System.Net.Http.Json;
using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using OpenFeature;
using flagboard.api.Controllers;
using flagboard.api.Services;
using flagboard.api.tests.Infrastructure;
using flagboard.servicedefaults.Flags;
using static flagboard.api.tests.Flags.FlagTables;

namespace flagboard.api.tests.Flags;

/// <summary>
/// J-052: <c>GET /Apps/{name}/flags</c>, one app's flags across environments, read from the table named after the app in
/// the central flag store, behind the <c>flag-grid</c> flag and for signed-in users when sign-in is on.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class FlagGridEndpointTests : IAsyncLifetime
{
    private const string Flag = "flag-grid";
    private const string App = "shop";
    private const string Url = "/Apps/shop/flags";

    private readonly ApiFactory _factory = new();
    private readonly TableClient _table = Substitute.For<TableClient>();
    private readonly IFlagStoreTables _store = Substitute.For<IFlagStoreTables>();

    public Task InitializeAsync()
    {
        _store.Table(Arg.Any<string>()).Returns(_table);
        Answer(_table, () => Pageable());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static TableEntity Described(string environment, string key, bool enabled, string description) =>
        new(environment, key) { ["Enabled"] = enabled, ["Description"] = description };

    private static ManifestFlagProvider GridOn() => new(FlagManifest.Parse($$"""[{ "key": "{{Flag}}", "default": true }]"""));

    /// <summary>The API over <see cref="_store"/>, with flag-grid on unless <paramref name="flagOn"/> is false.</summary>
    private WebApplicationFactory<Program> Host(bool flagOn = true, bool signIn = false, IFlagStoreTables? store = null) =>
        _factory.WithWebHostBuilder(b =>
        {
            if (signIn)
            {
                b.UseSetting("Auth:Authority", "https://login.example.test/realms/app");
                b.UseSetting("Auth:Audience", "flagboard-spa");
            }

            b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IFlagStoreTables>();
                services.AddSingleton(store ?? _store);
                if (flagOn)
                {
                    services.RemoveAll<FeatureProvider>();
                    services.AddSingleton<FeatureProvider>(GridOn());
                }

                if (signIn)
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ClaimsAuthHandler>(ClaimsAuthHandler.SchemeName, null);
                    services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = ClaimsAuthHandler.SchemeName);
                }
            });
        });

    private async Task<AppFlagsController.AppFlagGrid> GridAsync() =>
        (await Host().CreateClient().GetFromJsonAsync<AppFlagsController.AppFlagGrid>(Url))!;

    [Fact]
    public async Task The_flags_json_declares_flag_grid_off()
    {
        var manifest = FlagManifest.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, FlagManifest.FileName)));

        manifest.Default(Flag).ShouldBe(false);
    }

    [Fact]
    public async Task AC1_environments_are_ordered_preview_dev_staging_prod_then_the_rest_and_flags_A_to_Z()
    {
        Answer(_table, () => Pageable(
            Row("prod", "zeta", true),
            Row("preview", "alpha", true),
            Row("qa", "mid", false),
            Row("dev", "zeta", false),
            Row("prod", "alpha", false)));

        var grid = await GridAsync();

        grid.App.ShouldBe(App);
        grid.Environments.ShouldBe(new[] { "preview", "dev", "prod", "qa" });
        grid.Flags.Select(f => f.Key).ShouldBe(new[] { "alpha", "mid", "zeta" });
        _store.Received().Table(App);
    }

    [Fact]
    public async Task AC1_known_environments_come_in_their_own_order_before_the_others_alphabetically()
    {
        Answer(_table, () => Pageable(
            Row("uat", "a", true), Row("prod", "a", true), Row("staging", "a", true),
            Row("dev", "a", true), Row("preview", "a", true), Row("demo", "a", true)));

        var grid = await GridAsync();

        grid.Environments.ShouldBe(new[] { "preview", "dev", "staging", "prod", "demo", "uat" });
    }

    [Fact]
    public async Task AC2_a_cell_is_its_rows_Enabled_and_null_where_there_is_no_row()
    {
        Answer(_table, () => Pageable(
            Row("preview", "fresh", true),
            Row("preview", "old", true),
            Row("dev", "old", false),
            Row("prod", "old", true)));

        var grid = await GridAsync();

        var fresh = grid.Flags.Single(f => f.Key == "fresh");
        fresh.Enabled["preview"].ShouldBe(true);
        fresh.Enabled["dev"].ShouldBeNull();
        fresh.Enabled["prod"].ShouldBeNull();
        var old = grid.Flags.Single(f => f.Key == "old");
        old.Enabled["preview"].ShouldBe(true);
        old.Enabled["dev"].ShouldBe(false);
        old.Enabled["prod"].ShouldBe(true);
    }

    [Fact]
    public async Task AC2_null_reaches_the_wire_as_null_not_false_or_missing()
    {
        Answer(_table, () => Pageable(Row("preview", "fresh", true), Row("dev", "other", false)));

        var json = await Host().CreateClient().GetStringAsync(Url);

        json.ShouldContain("\"enabled\":{\"preview\":true,\"dev\":null}");
    }

    [Fact]
    public async Task AC3_a_flags_description_is_the_first_non_empty_one_on_any_of_its_rows()
    {
        Answer(_table, () => Pageable(
            Row("preview", "a", true),
            Described("dev", "a", false, ""),
            Described("prod", "a", false, "The new checkout"),
            Row("preview", "b", true)));

        var grid = await GridAsync();

        grid.Flags.Single(f => f.Key == "a").Description.ShouldBe("The new checkout");
        grid.Flags.Single(f => f.Key == "b").Description.ShouldBeNull();
    }

    [Fact]
    public async Task AC4_an_app_table_with_no_rows_is_200_with_no_environments_and_no_flags()
    {
        Answer(_table, () => Pageable());

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var grid = (await response.Content.ReadFromJsonAsync<AppFlagsController.AppFlagGrid>())!;
        grid.App.ShouldBe(App);
        grid.Environments.ShouldBeEmpty();
        grid.Flags.ShouldBeEmpty();
    }

    [Fact]
    public async Task AC5_with_sign_in_on_an_anonymous_caller_is_refused_with_401()
    {
        var response = await Host(signIn: true).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC5_with_sign_in_on_a_signed_in_caller_without_FlagAdmin_gets_200()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Add(ClaimsAuthHandler.ClaimsHeader, "sub=user-1;roles=Reader");

        var response = await Host(signIn: true).CreateClient().SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task With_sign_in_off_there_is_no_scheme_to_challenge_with_and_the_read_does_not_throw()
    {
        var response = await Host(signIn: false).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AC7_with_flag_grid_off_the_endpoint_is_404_and_reads_nothing()
    {
        var response = await Host(flagOn: false).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC8_with_flag_grid_on_the_endpoint_returns_the_grid()
    {
        Answer(_table, () => Pageable(Row("preview", "a", true)));

        var response = await Host(flagOn: true).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<AppFlagsController.AppFlagGrid>())!.Flags.Single().Key.ShouldBe("a");
    }

    [Theory]
    [InlineData("1shop")]
    [InlineData("sh")]
    [InlineData("shop-two")]
    [InlineData("shop%20eq%20x")]
    [InlineData("shop'or'1")]
    public async Task A_name_that_is_not_an_Azure_table_name_is_400_before_any_storage_call(string name)
    {
        var response = await Host().CreateClient().GetAsync($"/Apps/{name}/flags");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task The_table_is_read_without_a_filter_and_only_the_four_columns_it_shows()
    {
        Answer(_table, () => Pageable());

        await GridAsync();

        _table.Received(1).QueryAsync<TableEntity>(
            (string?)null,
            Arg.Any<int?>(),
            Arg.Is<IEnumerable<string>>(s => s.OrderBy(c => c).SequenceEqual(new[] { "Description", "Enabled", "PartitionKey", "RowKey" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_app_with_no_table_is_a_404_problem_not_a_500()
    {
        _table.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new RequestFailedException(404, "The table specified does not exist.", "TableNotFound", null));

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task With_no_flag_store_connected_it_is_a_503_problem_not_a_500()
    {
        var none = Substitute.For<IFlagStoreTables>();
        none.Table(Arg.Any<string>()).Returns((TableClient?)null);

        var response = await Host(store: none).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }
}
