using System.Text.Json;

namespace flagboard.apphost.tests;

/// <summary>Reads the JSON <c>aspire otel traces|logs --format Json</c> prints: attribute values are strings.</summary>
internal static class OtelJson
{
    public static IEnumerable<JsonElement> Spans(JsonElement trace) =>
        trace.GetProperty("spans").EnumerateArray();

    public static string Kind(JsonElement span) => span.GetProperty("kind").GetString()!;

    public static string Name(JsonElement span) => span.GetProperty("name").GetString()!;

    /// <summary>A call to the data store: a Client span with the database conventions, or for dbProvider none (an Azure
    /// Table) the Azure SDK's tag, as the Azure Monitor distro reads it.</summary>
    public static bool IsDatabase(JsonElement span) =>
        Kind(span) == "Client" && (Attribute(span, "db.system") is not null || Attribute(span, "db.system.name") is not null
            || Attribute(span, "az.namespace") == "Microsoft.Tables"
            );

    public static string? Attribute(JsonElement item, string key) =>
        item.TryGetProperty("attributes", out var attributes) && attributes.TryGetProperty(key, out var value)
            ? value.GetString()
            : null;
}
