using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Azure;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using NSubstitute;
using flagboard.api.Controllers;
using flagboard.api.Services;
using flagboard.api.tests.Infrastructure;
using static flagboard.api.tests.Flags.FlagTables;

namespace flagboard.api.tests.Flags;

/// <summary>
/// J-055: <c>GET /Apps/{name}/history</c>, the newest 50 rows of an app's <c>&lt;name&gt;audit</c> table, read-only, for
/// signed-in users when sign-in is on. No flag: the human chose to ship it live.
/// </summary>
[Trait(TestCategories.Category, TestCategories.Integration)]
public sealed class AppHistoryEndpointTests : IAsyncLifetime
{
    private const string App = "shop";
    private const string Url = "/Apps/shop/history";
    private const string ControllerCategory = "flagboard.api.Controllers.AppHistoryController";
    private const string EntityType = "AppHistory";

    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory = new();
    private readonly TableClient _audit = Substitute.For<TableClient>();
    private readonly IFlagStoreTables _store = Substitute.For<IFlagStoreTables>();
    private readonly CapturingLogProcessor _logs = new();

    public Task InitializeAsync()
    {
        _store.Table(Arg.Any<string>()).Returns(_audit);
        Answer(_audit, () => Pageable());
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>
    /// <paramref name="count"/> audit rows written by <see cref="FlagAudit.Entry"/>, one minute apart, handed back in
    /// RowKey order as the table would (newest first, from the inverted ticks), whatever order they were written in.
    /// </summary>
    private static TableEntity[] Seed(int count) =>
        Enumerable.Range(0, count)
            .Select(i => FlagAudit.Entry($"flag{i}", i % 2 == 0 ? "dev" : "prod", i % 3 == 0, i % 3 != 0, $"user{i}@example.test",
                Start.AddMinutes(i)))
            .OrderBy(e => e.RowKey, StringComparer.Ordinal)
            .ToArray();

    private void Seeded(int count) => Answer(_audit, () => Pageable(Seed(count)));

    private WebApplicationFactory<Program> Host(bool signIn = false, IFlagStoreTables? store = null) =>
        _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Serilog:MinimumLevel:Default", "Debug");
            if (signIn)
            {
                b.UseSetting("Auth:Authority", "https://login.example.test/realms/app");
                b.UseSetting("Auth:Audience", "flagboard-spa");
            }

            b.ConfigureTestServices(services =>
            {
                services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddProcessor(_logs));
                services.RemoveAll<IFlagStoreTables>();
                services.AddSingleton(store ?? _store);

                if (signIn)
                {
                    services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ClaimsAuthHandler>(ClaimsAuthHandler.SchemeName, null);
                    services.PostConfigure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = ClaimsAuthHandler.SchemeName);
                }
            });
        });

    private async Task<AppHistoryController.AppHistory> HistoryAsync() =>
        (await Host().CreateClient().GetFromJsonAsync<AppHistoryController.AppHistory>(Url))!;

    [Fact]
    public async Task AC1_55_rows_read_as_the_newest_50_newest_first_with_every_field()
    {
        Seeded(55);

        var history = await HistoryAsync();

        history.App.ShouldBe(App);
        history.Entries.Count.ShouldBe(50);
        history.Entries.Select(e => e.When).ShouldBe(history.Entries.Select(e => e.When).OrderByDescending(w => w));
        history.Entries.Select(e => e.When).Distinct().Count().ShouldBe(50);

        // The newest is row 54, the oldest shown row 5.
        var newest = history.Entries[0];
        newest.ShouldBe(new AppHistoryController.AuditEntry("flag54", "dev", true, false, "user54@example.test", Start.AddMinutes(54)));
        history.Entries[^1].ShouldBe(new AppHistoryController.AuditEntry("flag5", "prod", false, true, "user5@example.test", Start.AddMinutes(5)));
        _store.Received().Table(FlagAudit.TableOf(App));
    }

    [Fact]
    public async Task AC1_the_wire_names_are_flag_environment_oldValue_newValue_who_when()
    {
        Seeded(1);

        var json = await Host().CreateClient().GetStringAsync(Url);

        using var document = JsonDocument.Parse(json);
        var entry = document.RootElement.GetProperty("entries")[0];
        entry.EnumerateObject().Select(p => p.Name).ShouldBe(new[] { "flag", "environment", "oldValue", "newValue", "who", "when" });
        document.RootElement.GetProperty("more").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task AC1_the_audit_partition_is_read_with_a_page_size_and_only_the_six_columns_shown()
    {
        Seeded(3);

        await HistoryAsync();

        _audit.Received(1).QueryAsync<TableEntity>(
            $"PartitionKey eq '{FlagAudit.Partition}'",
            51,
            Arg.Is<IEnumerable<string>>(s => s.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(
                new[] { "Environment", "Flag", "NewValue", "OldValue", "When", "Who" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AC1_at_most_51_rows_are_read_even_when_the_table_answers_more()
    {
        var read = 0;
        var rows = Seed(200);
        Answer(_audit, () => AsyncPageable<TableEntity>.FromPages(
            rows.Chunk(10).Select(chunk => Page<TableEntity>.FromValues(chunk.Select(r => { read++; return r; }).ToArray(), null,
                Substitute.For<Response>()))));

        var history = await HistoryAsync();

        history.Entries.Count.ShouldBe(50);
        history.More.ShouldBeTrue();
        read.ShouldBeLessThanOrEqualTo(60);
    }

    [Fact]
    public async Task AC1_a_hand_written_row_without_the_audit_columns_does_not_fail_the_request()
    {
        var rows = Seed(3).Prepend(new TableEntity(FlagAudit.Partition, "0000000000000000000-hand") { ["Note"] = "by hand" }).ToArray();
        Answer(_audit, () => Pageable(rows));

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var history = (await response.Content.ReadFromJsonAsync<AppHistoryController.AppHistory>())!;
        history.Entries.Select(e => e.Flag).ShouldBe(new[] { "flag2", "flag1", "flag0" });
    }

    [Theory]
    [InlineData(51, true)]
    [InlineData(50, false)]
    [InlineData(3, false)]
    public async Task AC2_more_is_true_only_past_50_entries(int rows, bool more)
    {
        Seeded(rows);

        var history = await HistoryAsync();

        history.More.ShouldBe(more);
        history.Entries.Count.ShouldBe(Math.Min(rows, 50));
    }

    [Fact]
    public async Task AC3_with_sign_in_on_an_anonymous_caller_is_refused_with_401()
    {
        var response = await Host(signIn: true).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC3_a_signed_in_caller_without_FlagAdmin_gets_the_same_entries_as_a_FlagAdmin()
    {
        Seeded(5);
        var host = Host(signIn: true);

        async Task<string> ReadAs(string claims)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Url);
            request.Headers.Add(ClaimsAuthHandler.ClaimsHeader, claims);
            var response = await host.CreateClient().SendAsync(request);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return await response.Content.ReadAsStringAsync();
        }

        var reader = await ReadAs("sub=user-1;http://schemas.microsoft.com/ws/2008/06/identity/claims/role=Reader");
        var admin = await ReadAs("sub=user-2;http://schemas.microsoft.com/ws/2008/06/identity/claims/role=FlagAdmin");

        JsonDocument.Parse(reader).RootElement.GetProperty("entries").GetArrayLength().ShouldBe(5);
        reader.ShouldBe(admin);
    }

    [Fact]
    public async Task AC4_an_empty_audit_table_is_200_with_no_entries_and_more_false()
    {
        Answer(_audit, () => Pageable());

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var history = (await response.Content.ReadFromJsonAsync<AppHistoryController.AppHistory>())!;
        history.Entries.ShouldBeEmpty();
        history.More.ShouldBeFalse();
    }

    [Fact]
    public async Task AC4_no_audit_table_at_all_is_200_with_no_entries_and_more_false()
    {
        _audit.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new RequestFailedException(404, "The table specified does not exist.", "TableNotFound", null));

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var history = (await response.Content.ReadFromJsonAsync<AppHistoryController.AppHistory>())!;
        history.App.ShouldBe(App);
        history.Entries.ShouldBeEmpty();
        history.More.ShouldBeFalse();
    }

    [Fact]
    public async Task AC4_a_missing_audit_table_found_while_paging_is_also_no_entries()
    {
        _audit.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Throwing(new RequestFailedException(404, "The table specified does not exist.", "TableNotFound", null)));

        var history = await HistoryAsync();

        history.Entries.ShouldBeEmpty();
        history.More.ShouldBeFalse();
    }

    [Fact]
    public async Task AC4_a_name_too_long_to_have_an_audit_table_is_no_entries_and_queries_nothing()
    {
        var name = "a" + new string('b', 60);

        var response = await Host().CreateClient().GetAsync($"/Apps/{name}/history");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<AppHistoryController.AppHistory>())!.Entries.ShouldBeEmpty();
        _audit.DidNotReceive().QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("1shop")]
    [InlineData("sh")]
    [InlineData("shop-two")]
    [InlineData("shop%20eq%20x")]
    [InlineData("shop'or'1")]
    public async Task AC5_a_name_that_is_not_an_Azure_table_name_is_400_before_any_storage_call(string name)
    {
        var response = await Host().CreateClient().GetAsync($"/Apps/{name}/history");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC5_with_no_flag_store_connected_it_is_a_503_problem()
    {
        var none = Substitute.For<IFlagStoreTables>();
        none.Table(Arg.Any<string>()).Returns((TableClient?)null);

        var response = await Host(store: none).CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var record = RecordWith("History has no flag store to read");
        record.Attributes["entity.type"].ShouldBe(EntityType);
        record.Attributes["entity.id"].ShouldBe(App);
    }

    [Fact]
    public async Task AC5_any_other_storage_failure_is_a_503_problem_with_no_stack_trace()
    {
        _audit.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new RequestFailedException(403, "This request is not authorized.", "AuthorizationPermissionMismatch", null));

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("RequestFailedException");
        body.ShouldNotContain(" at ");
        var record = RecordWith("History could not read the audit table of {App}: {Status}");
        record.Level.ShouldBe(LogLevel.Warning);
        record.Attributes["entity.id"].ShouldBe(App);
    }

    [Fact]
    public async Task AC5_a_storage_failure_while_paging_is_also_a_503()
    {
        _audit.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Throwing(new RequestFailedException(500, "Server busy.", "ServerBusy", null)));

        var response = await Host().CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task AC6_writes_to_the_history_path_are_405(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), Url) { Content = JsonContent.Create(new { }) };

        var response = await Host().CreateClient().SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        _store.DidNotReceive().Table(Arg.Any<string>());
    }

    [Fact]
    public async Task AC6_the_served_contract_has_only_a_get_GetAppHistory_under_the_history_path()
    {
        using var document = JsonDocument.Parse(await Host().CreateClient().GetStringAsync("/openapi/v1.json"));

        var path = document.RootElement.GetProperty("paths").GetProperty("/Apps/{name}/history");
        path.EnumerateObject().Select(p => p.Name).Where(n => n != "parameters").ShouldBe(new[] { "get" });
        path.GetProperty("get").GetProperty("operationId").GetString().ShouldBe("GetAppHistory");
    }

    [Fact]
    public async Task The_read_logs_under_the_app()
    {
        Seeded(2);

        await HistoryAsync();

        var record = RecordWith("Read the history of {App}: {Entries} entries, more: {More}");
        record.Level.ShouldBe(LogLevel.Debug);
        record.Attributes["entity.type"].ShouldBe(EntityType);
        record.Attributes["entity.id"].ShouldBe(App);
    }

    /// <summary>A query that is made, then fails when its first page is read, as the real client does.</summary>
    private static AsyncPageable<TableEntity> Throwing(Exception e) => new ThrowingPageable(e);

    private sealed class ThrowingPageable(Exception e) : AsyncPageable<TableEntity>
    {
        public override async IAsyncEnumerable<Page<TableEntity>> AsPages(string? continuationToken = null, int? pageSizeHint = null)
        {
            await Task.Yield();
            throw e;
#pragma warning disable CS0162
            yield break;
#pragma warning restore CS0162
        }
    }

    private CapturedLog RecordWith(string format) =>
        _logs.Records.Where(r => r.Category == ControllerCategory && Equals(r.Attributes.GetValueOrDefault("{OriginalFormat}"), format))
            .ShouldHaveSingleItem();
}
