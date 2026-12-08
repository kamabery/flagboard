using flagboard.servicedefaults.Flags;

namespace flagboard.api.tests.Flags;

/// <summary>
/// `dotnet run --project src/flagboard.api -- flags register` (scope 4): the register step, run by the AppHost on Azurite
/// and by a deploy with its own identity. With no store it skips with a note and never fails a deploy.
/// </summary>
public sealed class FlagsCommandTests : IDisposable
{
    private readonly string _manifest = Path.Combine(Path.GetTempPath(), $"flags-{Guid.NewGuid():N}.json");
    private readonly StringWriter _out = new() { NewLine = "\n" };

    public FlagsCommandTests() => File.WriteAllText(_manifest, """[{ "key": "a", "default": false }]""");

    public void Dispose() => File.Delete(_manifest);

    private Task<int> Run(params string[] args) => FlagsCommand.RunAsync([.. args, $"--Flags:Manifest={_manifest}"], _out, CancellationToken.None);

    [Fact]
    public void Only_a_flags_command_is_one()
    {
        FlagsCommand.Is(["flags", "register"]).ShouldBeTrue();
        FlagsCommand.Is([]).ShouldBeFalse();
        FlagsCommand.Is(["--urls", "http://+:8080"]).ShouldBeFalse();
    }

    [Fact]
    public async Task Register_with_no_store_skips_with_a_note_and_exits_0()
    {
        (await Run("flags", "register")).ShouldBe(0);

        _out.ToString().ShouldBe("flags register: no flag store (Flags:TableEndpoint and Flags:TableName, or ConnectionStrings:flags); nothing to register\n");
    }

    [Fact]
    public async Task A_manifest_that_does_not_parse_exits_1()
    {
        File.WriteAllText(_manifest, "[{ \"key\": ");

        (await Run("flags", "register")).ShouldBe(1);

        _out.ToString().ShouldStartWith("flags register: flags.json is not valid JSON", Case.Sensitive);
    }

    [Theory]
    [InlineData("flags")]
    [InlineData("flags", "list")]
    public async Task Anything_but_register_is_a_usage_error_with_exit_2(params string[] args)
    {
        (await Run(args)).ShouldBe(2);

        _out.ToString().ShouldBe("flags: usage: flags register [--Flags:TableEndpoint=<url> --Flags:TableName=<name>]\n");
    }
}
