using System.Globalization;
using System.Security.Claims;
using Azure.Data.Tables;

namespace flagboard.api.Services;

/// <summary>
/// One toggle's row in an app's <c>&lt;app&gt;audit</c> table (J-053), the write side of the audit-row contract
/// <see cref="RegisteredAppsReader"/> reads: <see cref="RegisteredAppsReader.WhoColumn"/> and
/// <see cref="RegisteredAppsReader.WhenColumn"/>, plus the flag, the environment and the old and new value.
/// </summary>
/// <remarks>
/// Keys: every row of an app's audit table shares one partition (<see cref="Partition"/>), and the RowKey is the change's
/// time as inverted ticks, then a guid, so a plain query reads newest first (History, feature 4, wants the newest 50).
/// </remarks>
public static class FlagAudit
{
    public const string Partition = "toggle";
    public const string FlagColumn = "Flag";
    public const string EnvironmentColumn = "Environment";
    public const string OldValueColumn = "OldValue";
    public const string NewValueColumn = "NewValue";

    /// <summary>The audit table of <paramref name="app"/>: <c>&lt;app&gt;audit</c>.</summary>
    public static string TableOf(string app) => app + RegisteredAppsReader.AuditSuffix;

    public static TableEntity Entry(string flag, string environment, bool oldValue, bool newValue, string who, DateTimeOffset when)
    {
        var inverted = (DateTimeOffset.MaxValue.UtcTicks - when.UtcTicks).ToString("D19", CultureInfo.InvariantCulture);
        return new TableEntity(Partition, $"{inverted}-{Guid.NewGuid():N}")
        {
            [FlagColumn] = flag,
            [EnvironmentColumn] = environment,
            [OldValueColumn] = oldValue,
            [NewValueColumn] = newValue,
            [RegisteredAppsReader.WhoColumn] = who,
            [RegisteredAppsReader.WhenColumn] = when,
        };
    }

    /// <summary>
    /// Who toggled: the token's <c>preferred_username</c>, else its email (<c>email</c>, or <see cref="ClaimTypes.Email"/>
    /// where the handler mapped it), else its subject; <c>anonymous</c> when nobody is signed in (sign-in off, where
    /// <c>[RequireRole]</c> is open).
    /// </summary>
    public static string Who(ClaimsPrincipal user) =>
        new[] { "preferred_username", "email", ClaimTypes.Email, "sub", ClaimTypes.NameIdentifier }
            .Select(type => user.FindFirst(type)?.Value)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
        ?? "anonymous";
}
