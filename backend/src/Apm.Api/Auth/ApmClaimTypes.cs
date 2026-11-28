namespace Apm.Api.Auth;

/// <summary>Claim types of Keycloak access tokens as kept by <c>MapInboundClaims = false</c>.</summary>
public static class ApmClaimTypes
{
    public const string Issuer = "iss";
    public const string Subject = "sub";
    public const string Name = "name";
    public const string PreferredUsername = "preferred_username";
    public const string Email = "email";
    public const string RealmAccess = "realm_access";

    /// <summary>Role claim added by <see cref="KeycloakRolesClaimsTransformation"/>; also the <c>RoleClaimType</c>.</summary>
    public const string Role = "role";
}
