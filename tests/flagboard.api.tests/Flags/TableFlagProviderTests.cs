using Azure;
using Azure.Data.Tables;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OpenFeature.Constant;
using flagboard.servicedefaults.Flags;
using static flagboard.api.tests.Flags.FlagTables;

namespace flagboard.api.tests.Flags;

/// <summary>
/// The provider an app with a flag store uses (F2, F9): its environment's rows of its own table, cached for the TTL,
/// falling back to the manifest default and never throwing into a request.
/// </summary>
public class TableFlagProviderTests
{
    private readonly TableClient _table = Substitute.For<TableClient>();
    private readonly TestClock _clock = new();
    private readonly ListLogger<TableFlagProvider> _log = new();
    private readonly FlagManifest _manifest = FlagManifest.Parse("""[{ "key": "a", "default": false }, { "key": "b", "default": true }]""");

    private TableFlagProvider Provider() => new(_table, _manifest, "dev", _clock, _log, TimeSpan.FromSeconds(30));

    [Fact]
    public async Task A_stored_value_wins_over_the_manifest_default()
    {
        Answer(_table, () => Pageable(Row("dev", "a", true)));

        var r = await Provider().ResolveBooleanValueAsync("a", false);

        (r.Value, r.Variant, r.Reason, r.ErrorType).ShouldBe((true, "on", Reason.Static, ErrorType.None));
    }

    [Fact]
    public async Task It_reads_only_its_own_environments_rows()
    {
        Answer(_table, () => Pageable());

        await Provider().ResolveBooleanValueAsync("a", false);

        _table.Received(1).QueryAsync<TableEntity>("PartitionKey eq 'dev'", Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_missing_row_is_the_manifest_default_and_an_undeclared_flag_is_not_found()
    {
        Answer(_table, () => Pageable());
        var provider = Provider();

        var missing = await provider.ResolveBooleanValueAsync("b", false);
        var undeclared = await provider.ResolveBooleanValueAsync("zzz", true);

        (missing.Value, missing.Variant, missing.Reason, missing.ErrorType).ShouldBe((true, "on", Reason.Default, ErrorType.None));
        (undeclared.Value, undeclared.ErrorType).ShouldBe((true, ErrorType.FlagNotFound));
    }

    [Fact]
    public async Task Within_the_TTL_it_reads_the_store_once_and_after_it_reads_again()
    {
        var enabled = false;
        Answer(_table, () => Pageable(Row("dev", "a", enabled)));
        var provider = Provider();

        (await provider.ResolveBooleanValueAsync("a", true)).Value.ShouldBeFalse();
        enabled = true;
        _clock.Now += TimeSpan.FromSeconds(29);
        (await provider.ResolveBooleanValueAsync("a", false)).Value.ShouldBeFalse();
        _clock.Now += TimeSpan.FromSeconds(2);
        (await provider.ResolveBooleanValueAsync("a", false)).Value.ShouldBeTrue();

        _table.ReceivedWithAnyArgs(2).QueryAsync<TableEntity>(default(string), default, default, default);
    }

    [Fact]
    public async Task A_store_error_is_the_manifest_default_with_an_error_logged_once_per_TTL_and_never_thrown()
    {
        Answer(_table, () => throw new RequestFailedException(403, "This request is not authorized"));
        var provider = Provider();

        var r = await provider.ResolveBooleanValueAsync("b", false);
        await provider.ResolveBooleanValueAsync("a", true);
        _clock.Now += TimeSpan.FromSeconds(31);
        await provider.ResolveBooleanValueAsync("a", true);

        (r.Value, r.Reason, r.ErrorType).ShouldBe((true, Reason.Error, ErrorType.General));
        r.ErrorMessage.ShouldNotBeNull().ShouldContain("This request is not authorized", Case.Sensitive);
        _log.Entries.Count(e => e.Level == LogLevel.Warning).ShouldBe(2);
    }

    [Fact]
    public async Task A_store_timeout_is_a_store_error_too()
    {
        Answer(_table, () => throw new TaskCanceledException("The operation was cancelled because it exceeded the configured timeout"));

        var r = await Provider().ResolveBooleanValueAsync("b", false);

        (r.Value, r.ErrorType).ShouldBe((true, ErrorType.General));
    }

    [Fact]
    public async Task Only_booleans_resolve()
    {
        Answer(_table, () => Pageable(Row("dev", "a", true)));

        var r = await Provider().ResolveIntegerValueAsync("a", 7);

        (r.Value, r.ErrorType).ShouldBe((7, ErrorType.TypeMismatch));
    }
}
