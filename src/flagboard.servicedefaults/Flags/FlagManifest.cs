using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// flags.json at the repo root (specs/feature-flags-openfeature.md, F8): the flags this app reads, each with the value
/// it has where nobody set one. A JSON array of { key, description, default, owner, created }; ai-factory's
/// `factory check flags` fails the same manifests this refuses.
/// </summary>
public sealed class FlagManifest
{
    public const string FileName = "flags.json";

    private readonly Dictionary<string, bool> _defaults;

    private FlagManifest(IReadOnlyList<FlagDefinition> flags)
    {
        Flags = flags;
        _defaults = flags.ToDictionary(f => f.Key, f => f.Default, StringComparer.Ordinal);
    }

    public IReadOnlyList<FlagDefinition> Flags { get; }

    /// <summary>The flag's manifest default, or null when the manifest does not declare it.</summary>
    public bool? Default(string key) => _defaults.TryGetValue(key, out var d) ? d : null;

    /// <summary>
    /// The manifest at <c>Flags:Manifest</c>, else flags.json beside the app (the API copies it to its output); a missing
    /// file is an empty manifest.
    /// </summary>
    public static FlagManifest Load(IConfiguration configuration)
    {
        var path = configuration["Flags:Manifest"] is { Length: > 0 } p ? p : Path.Combine(AppContext.BaseDirectory, FileName);
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : new FlagManifest([]);
    }

    /// <summary>Parses the manifest; a <see cref="FormatException"/> names what is wrong with it.</summary>
    public static FlagManifest Parse(string json)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(json).RootElement; }
        catch (JsonException e) { throw new FormatException($"{FileName} is not valid JSON: {e.Message}", e); }
        if (root.ValueKind != JsonValueKind.Array || root.EnumerateArray().Any(f => f.ValueKind != JsonValueKind.Object))
            throw new FormatException($"{FileName} is not an array of flags");

        var flags = new List<FlagDefinition>();
        var n = 0;
        foreach (var f in root.EnumerateArray())
        {
            n++;
            var key = f.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            if (string.IsNullOrEmpty(key)) throw new FormatException($"{FileName} flag {n} has no key");
            if (!f.TryGetProperty("default", out var d) || d.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new FormatException($"{FileName} flag '{key}' has no boolean default");
            if (flags.Any(x => x.Key == key)) throw new FormatException($"{FileName} has '{key}' more than once");
            var description = f.TryGetProperty("description", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            flags.Add(new FlagDefinition(key, d.GetBoolean(), description));
        }
        return new FlagManifest(flags);
    }
}
