using OpenFeature.Constant;
using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>The provider with no flag store (F13): every flag is its manifest default.</summary>
public class ManifestFlagProviderTests
{
    private readonly ManifestFlagProvider _provider = new(FlagManifest.Parse("""[{ "key": "on-flag", "default": true }, { "key": "off-flag", "default": false }]"""));

    [Theory]
    [InlineData("on-flag", true, "on")]
    [InlineData("off-flag", false, "off")]
    public async Task A_declared_flag_is_its_manifest_default_with_its_variant(string key, bool value, string variant)
    {
        var r = await _provider.ResolveBooleanValueAsync(key, !value);

        (r.Value, r.Variant, r.Reason, r.ErrorType).ShouldBe((value, variant, Reason.Default, ErrorType.None));
    }

    [Fact]
    public async Task An_undeclared_flag_is_the_callers_default_and_not_found()
    {
        var r = await _provider.ResolveBooleanValueAsync("nope", true);

        (r.Value, r.ErrorType).ShouldBe((true, ErrorType.FlagNotFound));
    }

    [Fact]
    public async Task Only_booleans_resolve()
    {
        var r = await _provider.ResolveStringValueAsync("on-flag", "x");

        (r.Value, r.ErrorType).ShouldBe(("x", ErrorType.TypeMismatch));
    }
}
