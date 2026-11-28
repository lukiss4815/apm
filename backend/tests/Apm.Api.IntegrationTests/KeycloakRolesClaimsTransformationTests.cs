using System.Security.Claims;
using Apm.Api.Auth;

namespace Apm.Api.IntegrationTests;

public sealed class KeycloakRolesClaimsTransformationTests
{
    private static ClaimsPrincipal Principal(string realmAccess)
        => new(new ClaimsIdentity([new Claim("sub", "s"), new Claim("realm_access", realmAccess, "JSON")], "Bearer", "preferred_username", "role"));

    [Fact]
    public async Task Adds_only_apm_roles_and_is_idempotent()
    {
        var transformation = new KeycloakRolesClaimsTransformation();
        var principal = Principal("""{"roles":["default-roles-apm","Author","Admin","offline_access","author"]}""");

        await transformation.TransformAsync(principal);
        await transformation.TransformAsync(principal);

        Assert.Equal(["Author", "Admin"], principal.FindAll("role").Select(c => c.Value));
        Assert.True(principal.IsInRole("Admin"));
        Assert.False(principal.IsInRole("Reviewer"));
    }

    [Fact]
    public async Task Pre_existing_role_claims_are_removed_roles_come_only_from_realm_access()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim("sub", "s"),
                new Claim("role", "Admin"),            // e.g. a top-level "role" claim from a token mapper
                new Claim("role", "Reviewer"),
                new Claim("realm_access", """{"roles":["Author"]}""", "JSON"),
            ],
            "Bearer",
            "preferred_username",
            "role");
        var principal = new ClaimsPrincipal(identity);

        await new KeycloakRolesClaimsTransformation().TransformAsync(principal);

        Assert.Equal(["Author"], principal.FindAll("role").Select(c => c.Value));
        Assert.False(principal.IsInRole("Admin"));
        Assert.False(principal.IsInRole("Reviewer"));
    }

    [Fact]
    public async Task Role_claims_are_removed_when_realm_access_is_missing()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "s"), new Claim("role", "Admin")], "Bearer", "preferred_username", "role"));

        await new KeycloakRolesClaimsTransformation().TransformAsync(principal);

        Assert.Empty(principal.FindAll("role"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"roles":"Author"}""")]
    [InlineData("""[]""")]
    public async Task Malformed_realm_access_adds_no_roles(string realmAccess)
    {
        var principal = Principal(realmAccess);

        await new KeycloakRolesClaimsTransformation().TransformAsync(principal);

        Assert.Empty(principal.FindAll("role"));
    }

    [Fact]
    public async Task Unauthenticated_identities_are_not_changed()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("realm_access", """{"roles":["Admin"]}""")]));

        await new KeycloakRolesClaimsTransformation().TransformAsync(principal);

        Assert.Empty(principal.FindAll("role"));
    }
}
