using System.Security.Claims;
using Microsoft.Extensions.Hosting;
using OpenFeature.Model;

namespace flagboard.servicedefaults.Flags;

/// <summary>
/// The evaluation context for a request: its caller's <c>enduser.id</c> as the targeting key when signed in, so a later
/// targeting rule (F4's follow-up) has it. Anonymous callers evaluate with no context.
/// </summary>
public static class FlagContext
{
    public static EvaluationContext? For(ClaimsPrincipal? user) =>
        EnduserId.From(user) is { } id ? EvaluationContext.Builder().SetTargetingKey(id).Build() : null;
}
