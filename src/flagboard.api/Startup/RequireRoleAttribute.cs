namespace flagboard.api.Startup;

/// <summary>
/// Only a caller holding <paramref name="role"/> may call this action, or every action of this controller. The role is an
/// app role: declared in <c>auth_app_roles</c> (IaC, Entra External ID) and as a <c>spa</c> client role in the local
/// Keycloak realm. Enforced only when sign-in is on (<c>Auth:Authority</c> set), as writes are; see
/// <see cref="AuthConfigurator"/>. Several on one action must all hold.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireRoleAttribute(string role) : Attribute
{
    public string Role { get; } = role;
}
