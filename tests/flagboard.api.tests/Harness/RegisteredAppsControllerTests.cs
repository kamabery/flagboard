using System.Net;
using System.Net.Http.Json;
using Azure;
using Azure.Data.Tables;
using Azure.Data.Tables.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenFeature;
using OpenTelemetry.Logs;
using flagboard.api.Services;
using flagboard.api.tests.Flags;
using flagboard.api.tests.Infrastructure;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Harness;

/// <summary>
/// <c>GET /registered-apps</c> (J-051): every table in the flag store account but the audit tables, each with its flag
/// count, per-environment on/total and last change, behind <c>apps-list</c> and a signed-in caller.
/// </summary>
/// <remarks>
/// The account is a substituted <see cref="TableServiceClient"/> holding <c>alpha</c> (rows in prod and dev, some
/// enabled), <c>alphaaudit</c> (two rows), <c>beta</c> (no rows) and no <c>betaaudit</c>.
/// </remarks>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class RegisteredAppsControllerTests : IAsyncLifetime
{
    private const string Flag = "apps-list";
    private const string Authority = "https://login.example.test/realms/app";

    private static readonly DateTimeOffset Older = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Newer = new(2026, 12, 5, 14, 30, 0, TimeSpan.Zero);

    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static ManifestFlagProvider FlagIs(bool on) => new(FlagManifest.Parse($$"""[{ "key": "{{Flag}}", "default": {{(on ? "true" : "false")}} }]"""));

    /// <summary>The API with <c>apps-list</c> at <paramref name="flagOn"/>, the account <paramref name="account"/> (none: no store), and optionally sign-in on.</summary>
    private WebApplicationFactory<Program> Host(bool flagOn, TableServiceClient? account, bool signIn = false) =>
        _factory.WithWebHostBuilder(builder =>
        {
            if (signIn)
            {
                builder.UseSetting("Auth:Authority", Authority);
                builder.UseSetting("Auth:Audience", "flagboard-spa");
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<FeatureProvider>();
                services.AddSingleton<FeatureProvider>(FlagIs(flagOn));
                services.RemoveAllKeyed<TableServiceClient>(FlagStore.ConnectionName);
                if (account is not null) services.AddKeyedSingleton(FlagStore.ConnectionName, account);

                if (signIn)
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ClaimsAuthHandler>(ClaimsAuthHandler.SchemeName, null);
                    services.PostConfigure<AuthenticationOptions>(options =>
                    {
                        options.DefaultAuthenticateScheme = ClaimsAuthHandler.SchemeName;
                        options.DefaultChallengeScheme = ClaimsAuthHandler.SchemeName;
                    });
                }
            });
        });

    private static AsyncPageable<TableItem> Tables(params string[] names) =>
        AsyncPageable<TableItem>.FromPages([Page<TableItem>.FromValues(names.Select(n => TableModelFactory.TableItem(n)).ToList(), null, Substitute.For<Response>())]);

    private static TableEntity Audit(string who, DateTimeOffset when) => new("audit", Guid.NewGuid().ToString("N")) { ["Who"] = who, ["When"] = when };

    private static TableClient Table(params TableEntity[] rows)
    {
        var table = Substitute.For<TableClient>();
        FlagTables.Answer(table, () => FlagTables.Pageable(rows));
        return table;
    }

    /// <summary>alpha (prod 1/2 on, dev 2/3 on, 3 distinct keys), alphaaudit (two rows), beta (empty), no betaaudit.</summary>
    private static TableServiceClient SampleAccount()
    {
        // Each table is built before it is handed to Returns: NSubstitute cannot configure one substitute inside
        // another's Returns.
        var alpha = Table(
            FlagTables.Row("prod", "checkout", true),
            FlagTables.Row("prod", "search", false),
            FlagTables.Row("dev", "checkout", true),
            FlagTables.Row("dev", "search", true),
            FlagTables.Row("dev", "dark-mode", false));
        var alphaAudit = Table(
            Audit("older@example.test", Older),
            Audit("kurt@example.test", Newer));
        var beta = Table();

        var account = Substitute.For<TableServiceClient>();
        // Out of order, so the sort is the API's own.
        account.QueryAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns(_ => Tables("beta", "alphaaudit", "alpha"));
        account.GetTableClient("alpha").Returns(alpha);
        account.GetTableClient("alphaaudit").Returns(alphaAudit);
        account.GetTableClient("beta").Returns(beta);
        return account;
    }

    private static async Task<List<RegisteredApp>> ListAsync(HttpClient client)
    {
        var response = await client.GetAsync("/registered-apps");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<List<RegisteredApp>>())!;
    }

    [Fact]
    public async Task On_lists_every_table_but_the_audit_tables_sorted_by_name()
    {
        await using var host = Host(flagOn: true, SampleAccount());

        var apps = await ListAsync(host.CreateClient());

        apps.Select(a => a.Name).ShouldBe(["alpha", "beta"]);
    }

    [Fact]
    public async Task On_an_app_has_its_distinct_flag_count_per_environment_counts_and_newest_audit_row()
    {
        await using var host = Host(flagOn: true, SampleAccount());

        var alpha = (await ListAsync(host.CreateClient())).Single(a => a.Name == "alpha");

        alpha.ShouldSatisfyAllConditions(
            () => alpha.FlagCount.ShouldBe(3),
            // Pipeline order (preview, dev, staging, prod), then any other environment A to Z.
            () => alpha.Environments.ShouldBe([new EnvironmentFlags("dev", 2, 3), new EnvironmentFlags("prod", 1, 2)]),
            () => alpha.LastChange.ShouldNotBeNull().Who.ShouldBe("kurt@example.test"),
            () => alpha.LastChange!.When.ShouldBe(Newer));
    }

    [Fact]
    public async Task On_an_app_with_no_rows_and_no_audit_table_has_no_flags_no_environments_and_no_last_change()
    {
        await using var host = Host(flagOn: true, SampleAccount());

        var beta = (await ListAsync(host.CreateClient())).Single(a => a.Name == "beta");

        beta.ShouldSatisfyAllConditions(
            () => beta.FlagCount.ShouldBe(0),
            () => beta.Environments.ShouldBeEmpty(),
            () => beta.LastChange.ShouldBeNull());
    }

    [Fact]
    public async Task On_an_empty_audit_table_is_no_last_change()
    {
        var gamma = Table(FlagTables.Row("prod", "a", true));
        var gammaAudit = Table();
        var account = Substitute.For<TableServiceClient>();
        account.QueryAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>()).Returns(_ => Tables("gamma", "GammaAudit"));
        account.GetTableClient("gamma").Returns(gamma);
        account.GetTableClient("GammaAudit").Returns(gammaAudit);
        await using var host = Host(flagOn: true, account);

        var apps = await ListAsync(host.CreateClient());

        apps.Select(a => a.Name).ShouldBe(["gamma"]);
        apps[0].LastChange.ShouldBeNull();
        apps[0].Environments.ShouldBe([new EnvironmentFlags("prod", 1, 1)]);
    }

    [Fact]
    public async Task On_with_no_flag_store_configured_is_an_empty_list()
    {
        await using var host = Host(flagOn: true, account: null);

        (await ListAsync(host.CreateClient())).ShouldBeEmpty();
    }

    [Fact]
    public async Task On_an_unreadable_store_is_a_503_that_says_so_and_leaks_nothing()
    {
        var account = Substitute.For<TableServiceClient>();
        account.QueryAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Throws(new RequestFailedException(403, "secret-account AuthorizationPermissionMismatch token=abc"));
        await using var host = Host(flagOn: true, account);

        var response = await host.CreateClient().GetAsync("/registered-apps");
        var body = await response.Content.ReadAsStringAsync();
        var problem = System.Text.Json.JsonSerializer.Deserialize<ProblemDetails>(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
        problem.ShouldNotBeNull().Detail.ShouldBe("Could not read the flag store");
        body.ShouldNotContain("secret-account");
        body.ShouldNotContain("AuthorizationPermissionMismatch");
        body.ShouldNotContain("token=abc");
    }

    [Fact]
    public async Task On_a_table_that_cannot_be_read_is_a_503_too()
    {
        var account = Substitute.For<TableServiceClient>();
        account.QueryAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>()).Returns(_ => Tables("alpha"));
        var table = Substitute.For<TableClient>();
        table.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Throws(new HttpRequestException("No such host is known. (secret-account.table.core.windows.net:443)"));
        account.GetTableClient("alpha").Returns(table);
        await using var host = Host(flagOn: true, account);

        var response = await host.CreateClient().GetAsync("/registered-apps");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("secret-account");
    }

    [Fact]
    public async Task Off_is_a_404_and_the_sample_list_is_as_before()
    {
        await using var host = Host(flagOn: false, SampleAccount());
        var client = host.CreateClient();

        (await client.GetAsync("/registered-apps")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var sample = await client.GetAsync("/Apps");
        sample.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await sample.Content.ReadFromJsonAsync<List<flagboard.data.App>>()).ShouldNotBeNull().ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Off_by_default_in_flags_json()
    {
        var manifest = FlagManifest.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, FlagManifest.FileName)));

        manifest.Default(Flag).ShouldBe(false);
    }

    [Fact]
    public async Task With_sign_in_on_an_anonymous_caller_is_unauthorized()
    {
        await using var host = Host(flagOn: true, SampleAccount(), signIn: true);

        (await host.CreateClient().GetAsync("/registered-apps")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task With_sign_in_on_a_signed_in_caller_without_FlagAdmin_gets_the_list()
    {
        await using var host = Host(flagOn: true, SampleAccount(), signIn: true);
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(ClaimsAuthHandler.ClaimsHeader, "sub=user-1");

        (await ListAsync(client)).Select(a => a.Name).ShouldBe(["alpha", "beta"]);
    }

    [Theory]
    [InlineData("/Apps")]
    [InlineData("/flags")]
    [InlineData("/api/flags")]
    [InlineData("/auth/config")]
    [InlineData("/alive")]
    public async Task With_sign_in_on_the_other_reads_stay_anonymous(string path)
    {
        await using var host = Host(flagOn: true, SampleAccount(), signIn: true);

        (await host.CreateClient().GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task With_sign_in_off_the_list_needs_no_sign_in()
    {
        await using var host = Host(flagOn: true, SampleAccount());

        (await host.CreateClient().GetAsync("/registered-apps")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Rework 3: GET /registered-apps/{name}, one app's summary, the same shape as a list item.

    private const string ControllerCategory = "flagboard.api.Controllers.RegisteredAppsController";
    private const string NotFoundFormat = "Registered app not found";

    private CapturingLogProcessor CaptureLogs(WebApplicationFactory<Program> host, out WebApplicationFactory<Program> captured)
    {
        var logs = new CapturingLogProcessor();
        captured = host.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.ConfigureOpenTelemetryLoggerProvider(l => l.AddProcessor(logs))));
        return logs;
    }

    [Fact]
    public async Task One_app_is_its_list_item()
    {
        await using var host = Host(flagOn: true, SampleAccount());
        var client = host.CreateClient();

        var listed = (await ListAsync(client)).Single(a => a.Name == "alpha");
        var response = await client.GetAsync("/registered-apps/alpha");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var one = (await response.Content.ReadFromJsonAsync<RegisteredApp>()).ShouldNotBeNull();
        one.ShouldSatisfyAllConditions(
            () => one.Name.ShouldBe("alpha"),
            () => one.FlagCount.ShouldBe(listed.FlagCount),
            () => one.Environments.ShouldBe(listed.Environments),
            () => one.LastChange.ShouldBe(listed.LastChange));
    }

    [Fact]
    public async Task One_app_with_no_rows_and_no_audit_table_is_found_empty()
    {
        await using var host = Host(flagOn: true, SampleAccount());

        var beta = (await host.CreateClient().GetFromJsonAsync<RegisteredApp>("/registered-apps/beta")).ShouldNotBeNull();

        beta.ShouldSatisfyAllConditions(
            () => beta.FlagCount.ShouldBe(0),
            () => beta.Environments.ShouldBeEmpty(),
            () => beta.LastChange.ShouldBeNull());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("gamma")]
    [InlineData("alphaaudit")]
    public async Task An_unknown_app_is_a_404_problem(string name)
    {
        await using var host = Host(flagOn: true, SampleAccount());

        var response = await host.CreateClient().GetAsync($"/registered-apps/{name}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task An_unknown_app_logs_its_miss_at_Information_under_the_app()
    {
        await using var host = Host(flagOn: true, SampleAccount());
        var logs = CaptureLogs(host, out var captured);
        await using var _ = captured;

        await captured.CreateClient().GetAsync("/registered-apps/0");

        var record = logs.Records
            .Where(r => r.Category == ControllerCategory && Equals(r.Attributes.GetValueOrDefault("{OriginalFormat}"), NotFoundFormat))
            .ShouldHaveSingleItem();
        record.ShouldSatisfyAllConditions(
            () => record.Level.ShouldBe(Microsoft.Extensions.Logging.LogLevel.Information),
            () => record.Attributes["entity.type"].ShouldBe("RegisteredApp"),
            () => record.Attributes["entity.id"].ShouldBe("0"));
    }

    [Fact]
    public async Task One_app_with_no_flag_store_configured_is_a_404()
    {
        await using var host = Host(flagOn: true, account: null);

        (await host.CreateClient().GetAsync("/registered-apps/alpha")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task One_app_from_an_unreadable_store_is_a_503_that_leaks_nothing()
    {
        var account = Substitute.For<TableServiceClient>();
        account.QueryAsync(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Throws(new RequestFailedException(403, "secret-account AuthorizationPermissionMismatch token=abc"));
        await using var host = Host(flagOn: true, account);

        var response = await host.CreateClient().GetAsync("/registered-apps/alpha");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        body.ShouldContain("Could not read the flag store");
        body.ShouldNotContain("secret-account");
        body.ShouldNotContain("token=abc");
    }

    [Fact]
    public async Task One_app_with_the_flag_off_is_a_404()
    {
        await using var host = Host(flagOn: false, SampleAccount());

        (await host.CreateClient().GetAsync("/registered-apps/alpha")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task One_app_with_sign_in_on_needs_a_signed_in_caller()
    {
        await using var host = Host(flagOn: true, SampleAccount(), signIn: true);
        var anonymous = host.CreateClient();
        var signedIn = host.CreateClient();
        signedIn.DefaultRequestHeaders.Add(ClaimsAuthHandler.ClaimsHeader, "sub=user-1");

        (await anonymous.GetAsync("/registered-apps/alpha")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await signedIn.GetAsync("/registered-apps/alpha")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
