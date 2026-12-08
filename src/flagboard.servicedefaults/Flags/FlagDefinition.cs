namespace flagboard.servicedefaults.Flags;

/// <summary>One flag of flags.json: its key, the value it has where nobody set one, and what it is for.</summary>
public sealed record FlagDefinition(string Key, bool Default, string? Description);
