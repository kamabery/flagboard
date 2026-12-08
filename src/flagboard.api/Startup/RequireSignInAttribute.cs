namespace flagboard.api.Startup;

/// <summary>
/// A read that only a signed-in caller may make (reads are otherwise anonymous): this action, or every action of this
/// controller. No role is needed. Enforced only when sign-in is on (<c>Auth:Authority</c> set), as writes and
/// <see cref="RequireRoleAttribute"/> are; see <see cref="AuthConfigurator"/>. The first user is the apps list (J-051).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireSignInAttribute : Attribute;
