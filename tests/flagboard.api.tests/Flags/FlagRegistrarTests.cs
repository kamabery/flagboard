using Azure.Data.Tables;
using NSubstitute;
using flagboard.servicedefaults.Flags;
using static flagboard.api.tests.Flags.FlagTables;

namespace flagboard.api.tests.Flags;

/// <summary>
/// `flags register` (F8, F10): adds each manifest flag missing from an environment, ON in preview and the manifest
/// default elsewhere, and never touches a row that exists, so a value a human set survives.
/// </summary>
public class FlagRegistrarTests
{
    private readonly TableClient _table = Substitute.For<TableClient>();

    [Fact]
    public void The_environments_are_preview_dev_staging_and_prod()
    {
        FlagRegistrar.Environments.ShouldBe(["preview", "dev", "staging", "prod"]);
    }

    [Fact]
    public async Task Adds_only_the_missing_rows_on_in_preview_and_the_default_elsewhere()
    {
        var manifest = FlagManifest.Parse("""[{ "key": "a", "default": false }, { "key": "b", "default": true }]""");
        Answer(_table, () => Pageable(Row("dev", "a", true), Row("preview", "b", false), Row("prod", "a", false)));
        var added = new List<(string Env, string Key, bool Enabled)>();
        await _table.AddEntityAsync(Arg.Do<TableEntity>(e => added.Add((e.PartitionKey, e.RowKey, (bool)e["Enabled"]))), Arg.Any<CancellationToken>());

        var count = await new FlagRegistrar(_table, manifest).RegisterAsync(CancellationToken.None);

        added.ShouldBe(
        [
            ("preview", "a", true),
            ("staging", "a", false),
            ("dev", "b", true), ("staging", "b", true), ("prod", "b", true),
        ], ignoreOrder: true);
        count.ShouldBe(5);
    }

    [Fact]
    public async Task With_every_row_present_it_adds_nothing()
    {
        var manifest = FlagManifest.Parse("""[{ "key": "a", "default": false }]""");
        Answer(_table, () => Pageable([.. FlagRegistrar.Environments.Select(e => Row(e, "a", e == "prod"))]));

        (await new FlagRegistrar(_table, manifest).RegisterAsync(CancellationToken.None)).ShouldBe(0);

        await _table.DidNotReceiveWithAnyArgs().AddEntityAsync(default(TableEntity)!, default);
    }
}
