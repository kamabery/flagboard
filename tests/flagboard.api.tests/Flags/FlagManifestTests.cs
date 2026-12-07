using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// flags.json, the code-first list of flags (specs/feature-flags-openfeature.md, F8): a JSON array of
/// { key, description, default, owner, created }, the shape ai-factory's `factory check flags` checks.
/// </summary>
public class FlagManifestTests
{
    [Fact]
    public void Parses_each_flag_with_its_default()
    {
        var manifest = FlagManifest.Parse("""
            [
              { "key": "apps.bulk-complete", "description": "Complete many apps at once", "default": false, "owner": "kurt", "created": "2026-12-04" },
              { "key": "dark-mode", "default": true }
            ]
            """);

        manifest.Flags.Select(f => (f.Key, f.Default)).ShouldBe([("apps.bulk-complete", false), ("dark-mode", true)]);
        manifest.Flags[0].Description.ShouldBe("Complete many apps at once");
        manifest.Default("dark-mode").ShouldBe(true);
        manifest.Default("not-declared").ShouldBeNull();
    }

    [Theory]
    [InlineData("[{ \"key\": ", "flags.json is not valid JSON")]
    [InlineData("{ \"flags\": [] }", "flags.json is not an array of flags")]
    [InlineData("[{ \"default\": false }]", "flags.json flag 1 has no key")]
    [InlineData("[{ \"key\": \"a\", \"default\": \"no\" }]", "flags.json flag 'a' has no boolean default")]
    [InlineData("[{ \"key\": \"a\", \"default\": true }, { \"key\": \"a\", \"default\": false }]", "flags.json has 'a' more than once")]
    public void A_manifest_the_factory_would_fail_does_not_parse(string json, string message)
    {
        Should.Throw<FormatException>(() => FlagManifest.Parse(json)).Message.ShouldStartWith(message, Case.Sensitive);
    }
}
