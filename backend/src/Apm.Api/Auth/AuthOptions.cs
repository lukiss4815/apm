namespace Apm.Api.Auth;

/// <summary>Token validation settings (<c>Auth</c> section, authentication.md §3).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Public issuer URL that clients see, e.g. <c>http://localhost:8080/realms/apm</c>.</summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Internal OIDC metadata URL (Docker network), e.g. <c>http://keycloak:8080/realms/apm/.well-known/openid-configuration</c>.</summary>
    public string MetadataAddress { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public bool RequireHttpsMetadata { get; set; } = true;
}
