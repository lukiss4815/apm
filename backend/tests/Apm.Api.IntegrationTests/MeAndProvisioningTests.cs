using System.Net;
using System.Net.Http.Json;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// <c>GET /api/v1/me</c> and JIT provisioning through the full pipeline (claims transformation, provisioning
/// middleware, policies) with <see cref="TestAuthHandler"/> (B1 acceptance 3, authentication.md §4 and §8).
/// Each test uses its own subject, so tests stay independent on the shared database.
/// </summary>
public sealed class MeAndProvisioningTests(TestHostFixture host, PostgresContainerFixture postgres) : IClassFixture<TestHostFixture>
{
    private string ConnectionString => host.Factory.ConnectionString;

    private static string NewSubject() => "sub-" + Guid.NewGuid();

    private HttpClient Client(string subject, string? roles = null, string? name = null, string? email = null, string user = "author")
    {
        var client = host.Factory.CreateClientAs(user);
        client.DefaultRequestHeaders.Add("X-Test-Sub", subject);
        if (roles is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Roles", roles);
        }

        if (name is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Name", name);
        }

        if (email is not null)
        {
            client.DefaultRequestHeaders.Add("X-Test-Email", email);
        }

        return client;
    }

    private static async Task<MeBody> GetMeAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/me", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<MeBody>(TestContext.Current.CancellationToken))!;
    }

    private Task<long> CountAsync(string sql, params (string, object)[] parameters) => Db.ScalarAsync<long>(ConnectionString, sql, parameters);

    [Fact]
    public async Task First_request_creates_one_user_with_token_roles_and_one_identity_with_iss_and_sub()
    {
        var subject = NewSubject();
        using var client = Client(subject, roles: "default-roles-apm,Author,Reviewer,offline_access");

        var me = await GetMeAsync(client);

        Assert.Equal(["Author", "Reviewer"], me.Roles);
        Assert.Equal("Anna Author", me.DisplayName);
        Assert.Equal("author@apm.local", me.Email);
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM user_identities WHERE issuer = @i AND subject = @s AND user_id = @u",
            ("i", TestAuthHandler.Issuer), ("s", subject), ("u", me.Id)));
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM users WHERE id = @u AND roles = ARRAY['Author', 'Reviewer']::text[] AND display_name = 'Anna Author'",
            ("u", me.Id)));
    }

    [Fact]
    public async Task Subsequent_request_resolves_the_same_user_and_writes_nothing_within_five_minutes()
    {
        var subject = NewSubject();
        using var client = Client(subject);
        var first = await GetMeAsync(client);
        var xminBefore = await Db.ScalarAsync<string>(ConnectionString, "SELECT xmin::text FROM users WHERE id = @u", ("u", first.Id));

        var second = await GetMeAsync(client);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(xminBefore, await Db.ScalarAsync<string>(ConnectionString, "SELECT xmin::text FROM users WHERE id = @u", ("u", first.Id)));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM user_identities WHERE subject = @s", ("s", subject)));
    }

    [Fact]
    public async Task Last_seen_older_than_five_minutes_is_rewritten()
    {
        var subject = NewSubject();
        using var client = Client(subject);
        var me = await GetMeAsync(client);
        await Db.ExecuteAsync(ConnectionString, "UPDATE users SET last_seen_at = now() - interval '6 minutes' WHERE id = @u", ("u", me.Id));

        await GetMeAsync(client);

        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM users WHERE id = @u AND last_seen_at > now() - interval '1 minute'", ("u", me.Id)));
    }

    [Fact]
    public async Task Changed_profile_and_roles_are_written_on_the_next_request()
    {
        var subject = NewSubject();
        using (var before = Client(subject, roles: "Author"))
        {
            await GetMeAsync(before);
        }

        using var after = Client(subject, roles: "Author,Admin", name: "Anna Renamed", email: "renamed@apm.local");
        var me = await GetMeAsync(after);

        Assert.Equal(["Author", "Admin"], me.Roles);
        Assert.Equal("Anna Renamed", me.DisplayName);
        Assert.Equal("renamed@apm.local", me.Email);
    }

    [Fact]
    public async Task Missing_name_falls_back_to_preferred_username_and_missing_email_is_null()
    {
        using var client = Client(NewSubject(), name: TestAuthHandler.Absent, email: TestAuthHandler.Absent);

        var me = await GetMeAsync(client);

        Assert.Equal("author", me.DisplayName);
        Assert.Null(me.Email);
    }

    [Fact]
    public async Task Matching_email_does_not_link_accounts()
    {
        using var first = Client(NewSubject(), email: "same@apm.local");
        using var second = Client(NewSubject(), email: "same@apm.local");

        var a = await GetMeAsync(first);
        var b = await GetMeAsync(second);

        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2L, await CountAsync("SELECT count(*) FROM users WHERE email = 'same@apm.local'"));
    }

    [Fact]
    public async Task Two_identities_of_one_user_resolve_to_that_user()
    {
        var subject = NewSubject();
        var secondSubject = NewSubject();
        using var client = Client(subject);
        var me = await GetMeAsync(client);
        await Db.ExecuteAsync(
            ConnectionString,
            "INSERT INTO user_identities (id, user_id, issuer, subject) VALUES (@id, @u, @i, @s)",
            ("id", Guid.NewGuid()), ("u", me.Id), ("i", TestAuthHandler.Issuer), ("s", secondSubject));
        var usersBefore = await CountAsync("SELECT count(*) FROM users");

        using var other = Client(secondSubject);
        var resolved = await GetMeAsync(other);

        Assert.Equal(me.Id, resolved.Id);
        Assert.Equal(usersBefore, await CountAsync("SELECT count(*) FROM users"));
    }

    [Fact]
    public async Task Role_snapshot_is_written_before_application_logic_and_database_triggers_run()
    {
        var subject = NewSubject();
        using (var asAuthor = Client(subject, roles: "Author"))
        {
            var before = await asAuthor.GetFromJsonAsync<SnapshotBody>("/api/v1/_test/role-snapshot", TestContext.Current.CancellationToken);
            Assert.False(before!.DbHasReviewer);
        }

        using var asReviewer = Client(subject, roles: "Author,Reviewer");
        var after = await asReviewer.GetFromJsonAsync<SnapshotBody>("/api/v1/_test/role-snapshot", TestContext.Current.CancellationToken);

        Assert.True(after!.DbHasReviewer);                    // apm_has_role (used by triggers) sees the new role ...
        Assert.Equal(["Author", "Reviewer"], after.Roles);    // ... and so does ICurrentUser, in the same request
    }

    [Fact]
    public async Task Concurrent_first_requests_create_exactly_one_user()
    {
        // Own host and database, so the global user count is meaningful.
        await using var factory = new ApiFactory(await postgres.CreateDatabaseAsync());
        var subject = NewSubject();
        var clients = Enumerable.Range(0, 20).Select(_ =>
        {
            var client = factory.CreateClientAs("author");
            client.DefaultRequestHeaders.Add("X-Test-Sub", subject);
            return client;
        }).ToList();

        try
        {
            var responses = await Task.WhenAll(clients.Select(c => GetMeAsync(c)));

            Assert.Single(responses.Select(r => r.Id).Distinct());
            Assert.Equal(2L, await Db.ScalarAsync<long>(factory.ConnectionString, "SELECT count(*) FROM users")); // system user + one
            Assert.Equal(1L, await Db.ScalarAsync<long>(factory.ConnectionString, "SELECT count(*) FROM user_identities"));
        }
        finally
        {
            clients.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public async Task Health_endpoints_do_not_provision()
    {
        var subject = NewSubject();
        using var client = Client(subject);

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM user_identities WHERE subject = @s", ("s", subject)));
    }

    private sealed record MeBody(Guid Id, string? Email, string DisplayName, string[] Roles);

    private sealed record SnapshotBody(Guid UserId, string[] Roles, bool DbHasReviewer);
}
