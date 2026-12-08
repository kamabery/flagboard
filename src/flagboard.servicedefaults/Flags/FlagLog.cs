using Microsoft.Extensions.Logging;

namespace flagboard.servicedefaults.Flags;

/// <summary>The flags' logs, as [LoggerMessage] so they stay structured (CA1848).</summary>
internal static partial class FlagLog
{
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Feature flags for {FlagEnvironment} could not be read from table {FlagTable}; serving manifest defaults for {FlagTtl}")]
    public static partial void StoreUnreadable(ILogger logger, string flagEnvironment, string flagTable, TimeSpan flagTtl, Exception exception);
}
