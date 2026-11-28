using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Test-only authentication (authentication.md §8): <c>X-Test-User: author</c> builds a principal shaped like a validated
/// Keycloak token (iss, sub, name, preferred_username, email, realm_access JSON). Optional overrides:
/// <c>X-Test-Sub</c>, <c>X-Test-Name</c> and <c>X-Test-Email</c> (<c>-</c> = claim absent), <c>X-Test-Roles</c>
/// (comma-separated realm roles). Without the header there is no result, so the regular 401 path runs. Challenge and
/// forbid write no body.
/// </summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string Issuer = "https://test-idp.apm.local/realms/apm";
    public const string UserHeader = "X-Test-User";

    /// <summary>Value of X-Test-Name / X-Test-Email that omits the claim (HttpClient does not send empty headers).</summary>
    public const string Absent = "-";

    public static readonly IReadOnlyDictionary<string, TestUser> Users = new Dictionary<string, TestUser>
    {
        ["author"] = new("sub-author", "Anna Author", "author@apm.local", ["default-roles-apm", "Author", "offline_access"]),
        ["author2"] = new("sub-author2", "Bob Author", "author2@apm.local", ["default-roles-apm", "Author"]),
        ["reviewer"] = new("sub-reviewer", "Rita Reviewer", "reviewer@apm.local", ["Reviewer"]),
        ["lead"] = new("sub-lead", "Lee Lead", "lead@apm.local", ["default-roles-apm", "Author", "Reviewer"]),
        ["admin"] = new("sub-admin", "Ada Admin", "admin@apm.local", ["default-roles-apm", "Author", "Reviewer", "Admin"]),
    };

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var userName) || !Users.TryGetValue(userName.ToString(), out var user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var subject = Header("X-Test-Sub") ?? user.Subject;
        var name = Header("X-Test-Name") ?? user.Name;
        var email = Header("X-Test-Email") ?? user.Email;
        var roles = Header("X-Test-Roles")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? user.RealmRoles;

        var claims = new List<Claim>
        {
            new("iss", Issuer),
            new("sub", subject),
            new("preferred_username", userName.ToString()),
            new("realm_access", JsonSerializer.Serialize(new { roles }), "JSON"),
        };
        if (name != Absent)
        {
            claims.Add(new Claim("name", name));
        }

        if (email != Absent)
        {
            claims.Add(new Claim("email", email));
        }

        var identity = new ClaimsIdentity(claims, SchemeName, "preferred_username", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    private string? Header(string name) => Request.Headers.TryGetValue(name, out var value) ? value.ToString() : null;
}

public sealed record TestUser(string Subject, string Name, string Email, string[] RealmRoles);
