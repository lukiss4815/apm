using System.Security.Claims;
using System.Text.Json;
using Apm.Domain;
using Microsoft.AspNetCore.Authentication;

namespace Apm.Api.Auth;

/// <summary>
/// Derives the <c>role</c> claims ONLY from <c>realm_access.roles</c> of the validated principal: any pre-existing
/// <c>role</c> claim (e.g. a top-level <c>"role"</c> claim emitted by a token mapper) is removed first, then one claim
/// per APM realm role (Author, Reviewer, Admin) is added; other realm roles are ignored (authentication.md §3, §4.2).
/// Idempotent: ASP.NET Core may run it several times per request, and every run yields the same role claims.
/// </summary>
public sealed class KeycloakRolesClaimsTransformation : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        foreach (var identity in principal.Identities.Where(i => i.IsAuthenticated))
        {
            foreach (var existing in identity.FindAll(ApmClaimTypes.Role).ToList())
            {
                identity.RemoveClaim(existing);
            }

            foreach (var role in AppRoles.Normalize(ReadRealmRoles(identity)))
            {
                identity.AddClaim(new Claim(ApmClaimTypes.Role, role));
            }
        }

        return Task.FromResult(principal);
    }

    private static IEnumerable<string> ReadRealmRoles(ClaimsIdentity identity)
    {
        var realmAccess = identity.FindFirst(ApmClaimTypes.RealmAccess)?.Value;
        if (string.IsNullOrEmpty(realmAccess))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(realmAccess);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("roles", out var roles)
                || roles.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return roles.EnumerateArray()
                .Where(r => r.ValueKind == JsonValueKind.String)
                .Select(r => r.GetString()!)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
