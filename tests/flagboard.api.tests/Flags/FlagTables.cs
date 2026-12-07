using Azure;
using Azure.Data.Tables;
using NSubstitute;

namespace flagboard.api.tests.Flags;

/// <summary>A substituted flags table: rows are (environment, key, enabled), returned by any query.</summary>
internal static class FlagTables
{
    public static TableEntity Row(string environment, string key, bool enabled) => new(environment, key) { ["Enabled"] = enabled };

    public static AsyncPageable<TableEntity> Pageable(params TableEntity[] rows) =>
        AsyncPageable<TableEntity>.FromPages([Page<TableEntity>.FromValues(rows, null, Substitute.For<Response>())]);

    /// <summary>Every QueryAsync&lt;TableEntity&gt; with a string filter answers <paramref name="answer"/>'s result.</summary>
    public static void Answer(TableClient table, Func<AsyncPageable<TableEntity>> answer) =>
        table.QueryAsync<TableEntity>(Arg.Any<string>(), Arg.Any<int?>(), Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => answer());
}
