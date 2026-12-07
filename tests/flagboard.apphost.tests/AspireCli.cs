using System.Diagnostics;
using System.Text.Json;

namespace flagboard.apphost.tests;

/// <summary>Runs the aspire CLI against this repository's AppHost and parses its JSON output.</summary>
internal sealed class AspireCli(string appHostPath, IReadOnlyDictionary<string, string> environment)
{
    public async Task<JsonElement> JsonAsync(TimeSpan timeout, params string[] args)
    {
        var stdout = await RunAsync(timeout, [.. args, "--format", "Json"]);

        // Anything the CLI prints before the document (a status line) is not JSON.
        var start = stdout.IndexOfAny(['{', '[']);
        start.ShouldBeGreaterThanOrEqualTo(0, $"aspire {string.Join(' ', args)} printed no JSON:\n{stdout}");
        return JsonDocument.Parse(stdout[start..]).RootElement.Clone();
    }

    public async Task<string> RunAsync(TimeSpan timeout, params string[] args)
    {
        var info = new ProcessStartInfo("aspire")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        // Before any `--`: what follows it is passed through to the AppHost.
        var at = info.ArgumentList.IndexOf("--");
        foreach (var arg in new[] { "--apphost", appHostPath, "--nologo", "--non-interactive" })
        {
            if (at < 0)
            {
                info.ArgumentList.Add(arg);
            }
            else
            {
                info.ArgumentList.Insert(at++, arg);
            }
        }

        info.Environment["ASPIRE_NON_INTERACTIVE"] = "true";
        foreach (var (key, value) in environment)
        {
            info.Environment[key] = value;
        }

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException("The aspire CLI did not start. Is it on PATH? https://aspire.dev/get-started/install-cli/");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();

        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"aspire {string.Join(' ', args)} did not finish in {timeout}.");
        }

        process.ExitCode.ShouldBe(0, $"aspire {string.Join(' ', args)} failed:\n{await output}\n{await error}");
        return await output;
    }
}
