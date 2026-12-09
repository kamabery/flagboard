using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenFeature;
using flagboard.api.Controllers;
using flagboard.api.Services;
using flagboard.api.tests.Infrastructure;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// J-053: <c>PUT /Apps/{name}/flags/{environment}/{key}</c>, a FlagAdmin toggling one row's Enabled in an app's table of the
/// central flag store, audited to <c>&lt;app&gt;audit</c> first, behind the <c>flag-toggle</c> flag.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class FlagToggleEndpointTests : IAsyncLifetime
{
    private const string App = "shop";
    private const string Url = "/Apps/shop/flags/dev/checkout";
    private const string RoleClaim = ClaimTypes.Role;

    private static readonly ETag RowETag = new("W/\"datetime'2026-12-09T10%3A00%3A00Z'\"");
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory = new();
    private readonly TableClient _table = Substitute.For<TableClient>();
    private readonly TableClient _audit = Substitute.For<TableClient>();
    private readonly IFlagStoreTables _store = Substitute.For<IFlagStoreTables>();
    private readonly TestClock _clock = new() { Now = Now };

    public Task InitializeAsync()
    {
        _store.Table(App).Returns(_table);
        _store.Table(App + "audit").Returns(_audit);
        RowIs("dev", "checkout", false);
        _table.UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .Returns(Substitute.For<Response>());
        _audit.AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>()).Returns(Substitute.For<Response>());
        _audit.DeleteEntityAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ETag>(), Arg.Any<CancellationToken>())
            .Returns(Substitute.For<Response>());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private void RowIs(string environment, string key, bool enabled, ETag? etag = null)
    {
        var row = new TableEntity(environment, key) { ["Enabled"] = enabled, ["Description"] = "The new checkout", ETag = etag ?? RowETag };
        _table.GetEntityAsync<TableEntity>(environment, key, Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(Response.FromValue(row, Substitute.For<Response>()));
    }

    private static ManifestFlagProvider FlagsOn(params string[] keys) =>
        new(FlagManifest.Parse("[" + string.Join(",", keys.Select(k => $$"""{ "key": "{{k}}", "default": true }""")) + "]"));

    /// <summary>The API over <see cref="_store"/>, with flag-toggle on unless <paramref name="toggleOn"/> is false.</summary>
    private WebApplicationFactory<Program> Host(bool toggleOn = true, bool signIn = true, bool gridOn = false) =>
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
                services.AddSingleton(_store);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_clock);
                var on = new List<string>();
                if (toggleOn) on.Add("flag-toggle");
                if (gridOn) on.Add("flag-grid");
                services.RemoveAll<FeatureProvider>();
                services.AddSingleton<FeatureProvider>(FlagsOn([.. on]));

                if (signIn)
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ClaimsAuthHandler>(ClaimsAuthHandler.SchemeName, null);
                    services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = ClaimsAuthHandler.SchemeName);
                }
            });
        });

    private const string Admin = $"sub=user-1;preferred_username=ada;{RoleClaim}=FlagAdmin";

    private static HttpRequestMessage Put(string url, object body, string? claims = Admin)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) };
        if (claims is not null) request.Headers.Add(ClaimsAuthHandler.ClaimsHeader, claims);
        return request;
    }

    private async Task<HttpResponseMessage> ToggleAsync(bool enabled = true, bool expected = false, string? claims = Admin,
        string url = Url, WebApplicationFactory<Program>? host = null)
    {
        using var request = Put(url, new { enabled, expected }, claims);
        return await (host ?? Host()).CreateClient().SendAsync(request);
    }

    private TableEntity AuditRow() =>
        (TableEntity)_audit.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(TableClient.AddEntityAsync)).GetArguments()[0]!;

    private void NothingWritten()
    {
        foreach (var table in new[] { _table, _audit })
        {
            _ = table.DidNotReceive().AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
            _ = table.DidNotReceive().UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
            _ = table.DidNotReceive().UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
        }
    }

    // AC1

    [Fact]
    public async Task AC1_a_FlagAdmin_toggle_updates_the_row_with_the_ETag_it_read_and_answers_200()
    {
        var response = await ToggleAsync(enabled: true, expected: false);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<FlagToggleController.FlagState>())!;
        result.ShouldSatisfyAllConditions(
            () => result.App.ShouldBe(App),
            () => result.Environment.ShouldBe("dev"),
            () => result.Key.ShouldBe("checkout"),
            () => result.Enabled.ShouldBeTrue());
        await _table.Received(1).UpdateEntityAsync(
            Arg.Is<TableEntity>(e => e.PartitionKey == "dev" && e.RowKey == "checkout" && e.GetBoolean("Enabled") == true),
            RowETag,
            TableUpdateMode.Merge,
            Arg.Any<CancellationToken>());
        await _table.Received(1).GetEntityAsync<TableEntity>("dev", "checkout", Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC1_the_toggle_adds_exactly_one_audit_entity_with_its_columns()
    {
        await ToggleAsync(enabled: true, expected: false);

        await _audit.Received(1).AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
        var row = AuditRow();
        row.ShouldSatisfyAllConditions(
            () => row.GetString("Flag").ShouldBe("checkout"),
            () => row.GetString("Environment").ShouldBe("dev"),
            () => row.GetBoolean("OldValue").ShouldBe(false),
            () => row.GetBoolean("NewValue").ShouldBe(true),
            () => row.GetString("Who").ShouldBe("ada"),
            () => row.GetDateTimeOffset("When").ShouldBe(Now),
            () => row["Who"].ShouldBeOfType<string>(),
            () => row["When"].ShouldBeOfType<DateTimeOffset>(),
            () => row["OldValue"].ShouldBeOfType<bool>(),
            () => row["NewValue"].ShouldBeOfType<bool>());
        _ = _table.DidNotReceive().AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC1_turning_a_flag_off_audits_true_to_false()
    {
        RowIs("dev", "checkout", true);

        var response = await ToggleAsync(enabled: false, expected: true);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AuditRow().GetBoolean("OldValue").ShouldBe(true);
        AuditRow().GetBoolean("NewValue").ShouldBe(false);
    }

    [Fact]
    public async Task AC1_audit_rows_sort_newest_first_by_RowKey()
    {
        await ToggleAsync();
        var first = AuditRow().RowKey;
        _audit.ClearReceivedCalls();
        _clock.Now = Now.AddMinutes(1);

        await ToggleAsync();
        var second = AuditRow().RowKey;

        string.CompareOrdinal(second, first).ShouldBeLessThan(0);
    }

    // AC2

    [Theory]
    [InlineData("preferred_username=ada;email=ada@example.test", "ada")]
    [InlineData("email=ada@example.test", "ada@example.test")]
    [InlineData(ClaimTypes.Email + "=ada@mapped.test", "ada@mapped.test")]
    public async Task AC2_Who_is_the_preferred_username_else_the_email(string claims, string who)
    {
        var response = await ToggleAsync(claims: $"sub=user-1;{RoleClaim}=FlagAdmin;{claims}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        AuditRow().GetString("Who").ShouldBe(who);
    }

    // AC3

    [Fact]
    public async Task AC3_a_signed_in_caller_without_FlagAdmin_gets_403_and_nothing_is_written()
    {
        var response = await ToggleAsync(claims: $"sub=user-1;preferred_username=bob;{RoleClaim}=Reader");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        NothingWritten();
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC3_a_signed_out_caller_gets_401_and_nothing_is_written()
    {
        var response = await ToggleAsync(claims: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        NothingWritten();
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    // AC4

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    public async Task AC4_when_the_audit_row_cannot_be_written_the_toggle_is_a_503_and_the_flag_row_is_never_updated(int status)
    {
        _audit.AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException(status, "audit refused", status == 404 ? "TableNotFound" : "InternalError", null));

        var response = await ToggleAsync();

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        await _table.DidNotReceive().UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC4_the_flag_row_is_written_only_after_the_audit_row()
    {
        await ToggleAsync();

        Received.InOrder(() =>
        {
            _ = _audit.AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
            _ = _table.UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
        });
    }

    // AC5

    [Fact]
    public async Task AC5_when_the_row_differs_from_expected_the_toggle_is_a_409_with_the_current_value_and_writes_nothing()
    {
        RowIs("dev", "checkout", true);

        var response = await ToggleAsync(enabled: true, expected: false);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var current = (await response.Content.ReadFromJsonAsync<FlagToggleController.FlagState>())!;
        current.Enabled.ShouldBeTrue();
        NothingWritten();
    }

    [Fact]
    public async Task AC5_a_412_on_the_update_is_a_409_with_the_current_value_and_the_audit_row_is_deleted_again()
    {
        var changed = new TableEntity("dev", "checkout") { ["Enabled"] = true, ETag = new ETag("W/\"2\"") };
        _table.GetEntityAsync<TableEntity>("dev", "checkout", Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(
                Response.FromValue(new TableEntity("dev", "checkout") { ["Enabled"] = false, ETag = RowETag }, Substitute.For<Response>()),
                Response.FromValue(changed, Substitute.For<Response>()));
        _table.UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException(412, "Precondition failed", "UpdateConditionNotSatisfied", null));

        var response = await ToggleAsync(enabled: true, expected: false);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<FlagToggleController.FlagState>())!.Enabled.ShouldBeTrue();
        var audit = AuditRow();
        await _audit.Received(1).DeleteEntityAsync(audit.PartitionKey, audit.RowKey, Arg.Any<ETag>(), Arg.Any<CancellationToken>());
        await _audit.Received(1).AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
        await _table.Received(1).UpdateEntityAsync(Arg.Any<TableEntity>(), Arg.Any<ETag>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
        _ = _table.DidNotReceive().AddEntityAsync(Arg.Any<TableEntity>(), Arg.Any<CancellationToken>());
        _ = _table.DidNotReceive().UpsertEntityAsync(Arg.Any<TableEntity>(), Arg.Any<TableUpdateMode>(), Arg.Any<CancellationToken>());
    }

    // AC6

    [Theory]
    [InlineData("/Apps/shop/flags/dev/nosuchflag")]
    [InlineData("/Apps/shop/flags/nosuchenv/checkout")]
    public async Task AC6_a_key_or_environment_with_no_row_is_404_and_creates_nothing(string url)
    {
        _table.GetEntityAsync<TableEntity>(Arg.Is<string>(p => p != "dev"), Arg.Any<string>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException(404, "The specified resource does not exist.", "ResourceNotFound", null));
        _table.GetEntityAsync<TableEntity>("dev", Arg.Is<string>(k => k != "checkout"), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RequestFailedException(404, "The specified resource does not exist.", "ResourceNotFound", null));

        var response = await ToggleAsync(url: url);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        NothingWritten();
    }

    [Theory]
    [InlineData("1shop")]
    [InlineData("sh")]
    [InlineData("shop-two")]
    [InlineData("shop'or'1")]
    public async Task AC6_an_app_name_that_is_not_a_table_name_is_400_before_any_storage_call(string name)
    {
        var response = await ToggleAsync(url: $"/Apps/{name}/flags/dev/checkout");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    // AC7

    [Fact]
    public async Task AC7_with_flag_toggle_off_the_PUT_is_404_and_writes_nothing()
    {
        var response = await ToggleAsync(host: Host(toggleOn: false));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        NothingWritten();
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC7_with_flag_toggle_on_a_FlagAdmin_can_toggle_on_the_grid()
    {
        (await GridAsync(Host(gridOn: true), Admin)).CanToggle.ShouldBeTrue();
    }

    [Fact]
    public async Task AC7_with_flag_toggle_on_a_signed_in_caller_without_FlagAdmin_cannot_toggle_on_the_grid()
    {
        (await GridAsync(Host(gridOn: true), $"sub=user-1;{RoleClaim}=Reader")).CanToggle.ShouldBeFalse();
    }

    [Fact]
    public async Task AC7_with_flag_toggle_on_and_sign_in_off_the_grid_can_toggle()
    {
        (await GridAsync(Host(gridOn: true, signIn: false), null)).CanToggle.ShouldBeTrue();
    }

    [Fact]
    public async Task AC7_with_flag_toggle_off_nobody_can_toggle_on_the_grid()
    {
        (await GridAsync(Host(toggleOn: false, gridOn: true), Admin)).CanToggle.ShouldBeFalse();
    }

    private async Task<AppFlagsController.AppFlagGrid> GridAsync(WebApplicationFactory<Program> host, string? claims)
    {
        FlagTables.Answer(_table, () => FlagTables.Pageable(FlagTables.Row("dev", "checkout", false)));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Apps/shop/flags");
        if (claims is not null) request.Headers.Add(ClaimsAuthHandler.ClaimsHeader, claims);
        var response = await host.CreateClient().SendAsync(request);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<AppFlagsController.AppFlagGrid>())!;
    }

    // Security: the role is on the action itself, not inherited from somewhere that might move.

    [Fact]
    public void The_PUT_carries_RequireRole_FlagAdmin_on_the_action()
    {
        var method = typeof(FlagToggleController).GetMethod(nameof(FlagToggleController.Toggle))!;

        method.GetCustomAttributes(typeof(flagboard.api.Startup.RequireRoleAttribute), false)
            .Cast<flagboard.api.Startup.RequireRoleAttribute>()
            .Select(a => a.Role)
            .ShouldContain("FlagAdmin");
    }

    [Fact]
    public async Task The_flags_json_declares_flag_toggle_off()
    {
        var manifest = FlagManifest.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, FlagManifest.FileName)));

        manifest.Default("flag-toggle").ShouldBe(false);
    }
}
