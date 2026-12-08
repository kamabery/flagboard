using OpenFeature.Constant;
using OpenFeature.Model;

namespace flagboard.servicedefaults.Flags;

/// <summary>What both providers answer: v1 flags are booleans (F4), with an <c>on</c> / <c>off</c> variant.</summary>
internal static class FlagResults
{
    public static ResolutionDetails<bool> Value(string key, bool value, string reason) =>
        new(key, value, ErrorType.None, reason, value ? "on" : "off");

    public static ResolutionDetails<bool> NotFound(string key, bool defaultValue) =>
        new(key, defaultValue, ErrorType.FlagNotFound, Reason.Error, errorMessage: $"'{key}' is not in {FlagManifest.FileName}");

    public static Task<ResolutionDetails<T>> TypeMismatch<T>(string key, T defaultValue) =>
        Task.FromResult(new ResolutionDetails<T>(key, defaultValue, ErrorType.TypeMismatch, Reason.Error,
            errorMessage: "feature flags are booleans only"));
}
