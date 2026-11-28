using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// The real JwtBearer configuration (issuer, audience, lifetime, signature, RoleClaimType) with tokens signed by a locally
/// generated RSA key exposed through test metadata (B1 acceptance 3, backend-architecture.md §20.3).
/// </summary>
public sealed class JwtValidationTests(JwtValidationTests.JwtHostFixture host) : IClassFixture<JwtValidationTests.JwtHostFixture>
{
    public sealed class JwtHostFixture(PostgresContainerFixture postgres) : IAsyncLifetime
    {
        public FakeIdentityProvider Idp { get; } = new();

        public ApiFactory Factory { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            Factory = new ApiFactory(await postgres.CreateDatabaseAsync(), AuthMode.Jwt, Idp);
            _ = Factory.Server;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            Idp.Dispose();
        }
    }

    private async Task<HttpResponseMessage> GetAsync(string url, string? token)
    {
        using var client = host.Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Valid_token_returns_200_and_provisions_the_user()
    {
        var subject = "jwt-" + Guid.NewGuid();
        var token = host.Idp.CreateToken(subject, ["default-roles-apm", "Author", "offline_access"]);

        using var response = await GetAsync("/api/v1/me", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<MeBody>(TestContext.Current.CancellationToken);
        Assert.Equal(["Author"], me!.Roles);
        Assert.Equal("Jay Token", me.DisplayName);
        Assert.Equal("jwt@apm.local", me.Email);
        Assert.Equal(me.Id, await Db.ScalarAsync<Guid>(
            host.Factory.ConnectionString,
            "SELECT user_id FROM user_identities WHERE issuer = @i AND subject = @s",
            ("i", FakeIdentityProvider.Issuer), ("s", subject)));
    }

    [Fact]
    public async Task Missing_token_returns_401_problem_with_www_authenticate()
    {
        using var response = await GetAsync("/api/v1/me", token: null);

        await Problem.AssertAsync(response, 401, "unauthorized");
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    public static TheoryData<string> InvalidTokens => ["wrong issuer", "wrong audience", "expired", "bad signature"];

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Invalid_token_returns_401_problem_with_www_authenticate(string kind)
    {
        var subject = "jwt-invalid-" + Guid.NewGuid();
        var token = kind switch
        {
            "wrong issuer" => host.Idp.CreateToken(subject, ["Author"], issuer: "http://evil.test/realms/apm"),
            "wrong audience" => host.Idp.CreateToken(subject, ["Author"], audience: "another-api"),
            "expired" => host.Idp.CreateToken(subject, ["Author"], expires: DateTime.UtcNow.AddMinutes(-2)),
            "bad signature" => host.Idp.CreateToken(subject, ["Author"], wrongSignature: true),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        using var response = await GetAsync("/api/v1/me", token);

        await Problem.AssertAsync(response, 401, "unauthorized");
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("invalid_token", challenge.Parameter ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(0L, await Db.ScalarAsync<long>(
            host.Factory.ConnectionString, "SELECT count(*) FROM user_identities WHERE subject = @s", ("s", subject)));
    }

    [Fact]
    public async Task Realm_roles_map_to_role_claims_for_policies()
    {
        var admin = host.Idp.CreateToken("jwt-admin-" + Guid.NewGuid(), ["default-roles-apm", "Author", "Reviewer", "Admin"]);
        var author = host.Idp.CreateToken("jwt-author-" + Guid.NewGuid(), ["default-roles-apm", "Author"]);

        using var allowed = await GetAsync("/api/v1/_test/admin", admin);
        using var forbidden = await GetAsync("/api/v1/_test/admin", author);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        await Problem.AssertAsync(forbidden, 403, "forbidden");
    }

    [Fact]
    public async Task Top_level_role_claim_does_not_grant_a_role()
    {
        // A signed token whose top-level "role" claim says Admin, but realm_access.roles has no Admin.
        var subject = "jwt-role-claim-" + Guid.NewGuid();
        var token = host.Idp.CreateToken(
            subject,
            ["default-roles-apm", "Author"],
            extraClaims: new Dictionary<string, object> { ["role"] = "Admin" });

        using var admin = await GetAsync("/api/v1/_test/admin", token);
        using var me = await GetAsync("/api/v1/me", token);

        await Problem.AssertAsync(admin, 403, "forbidden");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<MeBody>(TestContext.Current.CancellationToken);
        Assert.Equal(["Author"], body!.Roles);
        Assert.Equal("{Author}", await Db.ScalarAsync<string>(
            host.Factory.ConnectionString,
            "SELECT u.roles::text FROM users u JOIN user_identities i ON i.user_id = u.id WHERE i.subject = @s",
            ("s", subject)));
    }

    public static TheoryData<string> MissingIdentityClaims => ["iss", "sub"];

    [Theory]
    [MemberData(nameof(MissingIdentityClaims))]
    public async Task Token_without_iss_or_sub_returns_401(string missing)
    {
        var subject = "jwt-missing-" + missing + "-" + Guid.NewGuid();
        var token = missing == "iss"
            ? host.Idp.CreateToken(subject, ["Author"], issuer: null)
            : host.Idp.CreateToken(subject: null, ["Author"]);

        using var response = await GetAsync("/api/v1/me", token);

        await Problem.AssertAsync(response, 401, "unauthorized");
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.Equal(0L, await Db.ScalarAsync<long>(
            host.Factory.ConnectionString,
            "SELECT count(*) FROM user_identities WHERE subject = @s OR issuer NOT IN (@i)",
            ("s", subject), ("i", FakeIdentityProvider.Issuer)));
    }

    private sealed record MeBody(Guid Id, string? Email, string DisplayName, string[] Roles);
}
