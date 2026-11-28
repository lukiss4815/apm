using System.Security.Claims;
using Apm.Api.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace Apm.Api.IntegrationTests;

/// <summary>Provisioning runs for every authenticated request to a non-anonymous endpoint, however authorization is declared.</summary>
public sealed class UserProvisioningMiddlewareTests
{
    private static readonly ClaimsPrincipal Authenticated = new(new ClaimsIdentity([new Claim("sub", "s")], "Bearer"));
    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());

    private sealed class RoleRequirementAttribute : Attribute, IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new RolesAuthorizationRequirement(["Admin"])];
    }

    public static TheoryData<string> ProtectedEndpoints => ["[Authorize]", "policy object", "requirement attribute", "no auth metadata"];

    private static Endpoint EndpointWith(string kind) => kind switch
    {
        "[Authorize]" => Endpoint(new AuthorizeAttribute()),
        "policy object" => Endpoint(new AuthorizationPolicyBuilder().RequireRole("Admin").Build()), // RequireAuthorization(policy)
        "requirement attribute" => Endpoint(new RoleRequirementAttribute()),
        "no auth metadata" => Endpoint(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static Endpoint Endpoint(params object[] metadata) => new(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "test");

    private static bool RequiresUser(ClaimsPrincipal user, Endpoint? endpoint)
    {
        var context = new DefaultHttpContext { User = user };
        context.SetEndpoint(endpoint);
        return UserProvisioningMiddleware.RequiresUser(context);
    }

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public void Authenticated_request_to_a_non_anonymous_endpoint_is_provisioned(string kind)
    {
        Assert.True(RequiresUser(Authenticated, EndpointWith(kind)));
    }

    [Fact]
    public void Allow_anonymous_endpoint_is_not_provisioned_even_with_authorize()
    {
        Assert.False(RequiresUser(Authenticated, Endpoint(new AuthorizeAttribute(), new AllowAnonymousAttribute())));
    }

    [Fact]
    public void Unmatched_route_is_not_provisioned()
    {
        Assert.False(RequiresUser(Authenticated, endpoint: null));
    }

    [Theory]
    [MemberData(nameof(ProtectedEndpoints))]
    public void Unauthenticated_request_is_not_provisioned(string kind)
    {
        Assert.False(RequiresUser(Anonymous, EndpointWith(kind)));
    }
}
