using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Locally generated RSA key exposed through OIDC test metadata (discovery document + JWKS) served by an in-memory
/// <see cref="HttpMessageHandler"/>, used as the JwtBearer backchannel. The real JwtBearer configuration of the API
/// fetches the metadata and validates tokens signed here (backend-architecture.md §20.3).
/// </summary>
public sealed class FakeIdentityProvider : IDisposable
{
    public const string Issuer = "http://fake-idp.test/realms/apm";
    public const string MetadataAddress = Issuer + "/.well-known/openid-configuration";
    public const string JwksUri = Issuer + "/protocol/openid-connect/certs";
    public const string Audience = "apm-api";
    private const string KeyId = "test-key-1";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RSA _otherRsa = RSA.Create(2048);

    public FakeIdentityProvider()
    {
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = KeyId };
        Handler = new MetadataHandler(SigningKey);
    }

    public RsaSecurityKey SigningKey { get; }

    public HttpMessageHandler Handler { get; }

    /// <summary>Creates an access token shaped like a Keycloak token. Every parameter can be broken for negative tests.</summary>
    public string CreateToken(
        string? subject,
        string[] realmRoles,
        string? name = "Jay Token",
        string? email = "jwt@apm.local",
        string? issuer = Issuer,
        string audience = Audience,
        DateTime? expires = null,
        bool wrongSignature = false,
        IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        var now = DateTime.UtcNow;
        var expiresAt = expires ?? now.AddMinutes(5);
        var claims = new Dictionary<string, object>
        {
            ["preferred_username"] = "jwt-" + (subject ?? "nosub"),
            ["realm_access"] = new Dictionary<string, object> { ["roles"] = realmRoles },
        };
        if (subject is not null)
        {
            claims["sub"] = subject;
        }

        foreach (var (type, value) in extraClaims ?? new Dictionary<string, object>())
        {
            claims[type] = value;
        }

        if (name is not null)
        {
            claims["name"] = name;
        }

        if (email is not null)
        {
            claims["email"] = email;
        }

        var key = wrongSignature ? new RsaSecurityKey(_otherRsa) { KeyId = KeyId } : SigningKey;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer, // null = token without "iss"
            Audience = audience,
            IssuedAt = expiresAt.AddMinutes(-10),
            NotBefore = expiresAt.AddMinutes(-10),
            Expires = expiresAt,
            Claims = claims,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    public void Dispose()
    {
        Handler.Dispose();
        _rsa.Dispose();
        _otherRsa.Dispose();
    }

    private sealed class MetadataHandler(RsaSecurityKey key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString();
            string? body = url switch
            {
                MetadataAddress => JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["issuer"] = Issuer,
                    ["jwks_uri"] = JwksUri,
                    ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
                }),
                JwksUri => JsonSerializer.Serialize(new { keys = new[] { PublicJwk() } }),
                _ => null,
            };

            var response = body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            return Task.FromResult(response);
        }

        private Dictionary<string, string> PublicJwk()
        {
            var parameters = key.Rsa.ExportParameters(includePrivateParameters: false);
            return new Dictionary<string, string>
            {
                ["kty"] = "RSA",
                ["use"] = "sig",
                ["alg"] = "RS256",
                ["kid"] = key.KeyId,
                ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
                ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
            };
        }
    }
}
