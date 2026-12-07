using Azure;
using Microsoft.Extensions.Hosting;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// <c>flags register</c>, run as <c>dotnet run --project src/flagboard.api -- flags register</c> (scope 4): adds
/// flags.json's missing rows to the store and exits, without starting the API. The AppHost runs it on Azurite; a
/// deploy runs it with its own identity. With no store it skips with a note and exits 0, so it never fails a deploy.
/// </summary>
public static class FlagsCommand
{
    public const string Usage = "flags: usage: flags register [--Flags:TableEndpoint=<url> --Flags:TableName=<name>]";

    /// <summary>The API's arguments name this command rather than the web host.</summary>
    public static bool Is(string[] args) => args.Length > 0 && args[0] == "flags";

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        if (args.Length < 2 || args[1] != "register")
        {
            output.WriteLine(Usage);
            return 2;
        }

        // The same configuration the API reads: appsettings, environment variables, then the rest of the arguments.
        var configuration = Host.CreateApplicationBuilder(args[2..]).Configuration;
        try
        {
            var manifest = FlagManifest.Load(configuration);
            if (FlagStore.Table(configuration) is not { } table)
            {
                output.WriteLine("flags register: no flag store (Flags:TableEndpoint and Flags:TableName, or ConnectionStrings:flags); nothing to register");
                return 0;
            }

            if (FlagStore.IsEmulator(configuration)) await table.CreateIfNotExistsAsync(cancellationToken);
            var added = await new FlagRegistrar(table, manifest).RegisterAsync(cancellationToken);
            output.WriteLine($"flags register: added {added} row(s) to table {table.Name} for {manifest.Flags.Count} flag(s)");
            return 0;
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or RequestFailedException)
        {
            output.WriteLine($"flags register: {e.Message}");
            return 1;
        }
    }
}
