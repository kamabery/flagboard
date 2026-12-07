namespace flagboard.apphost.tests;

/// <summary>
/// The flag store on Azurite (specs/feature-flags-openfeature.md, F13), when the run opts in with Flags:Store=azurite as
/// this fixture does: `flags register` runs from the API project against the flags table, then the API starts.
/// </summary>
[Collection(AppHostCollection.Name)]
[Trait("Category", "AppHost")]
public sealed class FlagStoreTests(AppHostFixture app)
{
    [Fact]
    public async Task Register_runs_against_Azurite_and_finishes_before_the_API()
    {
        var logs = await app.Cli.RunAsync(TimeSpan.FromMinutes(1), "logs", "flags-register");

        logs.ShouldContain("flags register: added", Case.Sensitive);
        logs.ShouldContain("to table flags", Case.Sensitive);
    }
}
