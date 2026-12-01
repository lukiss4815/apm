using System.Net;
using System.Text;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>Playbook endpoints (B3b; api.md §2–5, §7; workflow.md §3–4).</summary>
public sealed class PlaybooksTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private const string Url = "/api/v1/playbooks";
    private const string AuthorId = "(SELECT user_id FROM user_identities WHERE subject = 'sub-author')";

    private PlaybookApi Api => host.Api;

    private static Dictionary<string, string[]> Errors(JsonElement problem)
        => problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Create_returns_201_with_location_the_playbook_and_draft_v1()
    {
        var name = NewName("Install nginx");
        using var response = await Api.SendAsync("author", HttpMethod.Post, Url, new { name, description = "Web", targetGroupIds = new[] { host.Web, host.Database } });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await ReadAsync(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal($"/api/v1/playbooks/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(
            ["id", "name", "description", "owner", "targetGroups", "latestVersion", "latestApprovedVersion", "isArchived", "updatedAt",
             "createdAt", "draftVersionId", "allowedActions"],
            body.EnumerateObject().Select(p => p.Name));
        Assert.Equal(name, body.GetProperty("name").GetString());
        Assert.Equal("Anna Author", body.GetProperty("owner").GetProperty("displayName").GetString());
        Assert.Equal(["web", "database"], body.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        Assert.Equal(1, body.GetProperty("latestVersion").GetProperty("versionNumber").GetInt32());
        Assert.Equal("Draft", body.GetProperty("latestVersion").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("latestApprovedVersion").ValueKind);
        Assert.Equal(body.GetProperty("latestVersion").GetProperty("versionId").GetGuid(), VersionIdOf(body));
        Assert.Equal(["Update", "Archive"], Actions(body)); // a Draft exists → no CreateDraft

        var version = await Api.GetVersionAsync(VersionIdOf(body));
        Assert.Equal(1, version.GetProperty("versionNumber").GetInt32());
        Assert.False(version.GetProperty("become").GetBoolean());
        Assert.True(version.GetProperty("gatherFacts").GetBoolean());
        Assert.Equal(0, version.GetProperty("tasks").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, version.GetProperty("parentVersionId").ValueKind);
        Assert.Equal(1L, await Api.CountAsync($"SELECT count(*) FROM playbooks WHERE id = @id AND owner_id = {AuthorId}", ("id", id)));
    }

    [Theory]
    [InlineData("""{"name": "", "targetGroupIds": ["@web"]}""", "name")]
    [InlineData("""{"name": "   ", "targetGroupIds": ["@web"]}""", "name")]
    [InlineData("""{"name": "Line\nbreak", "targetGroupIds": ["@web"]}""", "name")]
    [InlineData("""{"name": "Ok", "targetGroupIds": []}""", "targetGroupIds")]
    [InlineData("""{"name": "Ok", "targetGroupIds": ["@web", "@web"]}""", "targetGroupIds")]
    [InlineData("""{"name": "Ok", "targetGroupIds": ["00000000-0000-0000-0000-000000000999"]}""", "targetGroupIds")]
    public async Task Create_level_1_errors_are_400_with_the_field_key_and_store_nothing(string body, string key)
    {
        var before = await Api.CountAsync("SELECT count(*) FROM playbooks");
        using var client = Api.As("author");

        using var response = await client.PostAsync(Url, Json(body.Replace("@web", host.Web.ToString(), StringComparison.Ordinal)), TestContext.Current.CancellationToken);

        Assert.Equal([key], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
        Assert.Equal(before, await Api.CountAsync("SELECT count(*) FROM playbooks"));
    }

    [Fact]
    public async Task Create_with_an_archived_group_is_400_on_target_group_ids()
    {
        var archived = await Api.CreateGroupAsync();
        await Api.ArchiveGroupAsync(archived);

        using var response = await Api.SendAsync("author", HttpMethod.Post, Url, new { name = NewName(), targetGroupIds = new[] { archived } });

        Assert.Equal(["targetGroupIds"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Theory]
    [InlineData("""{"targetGroupIds": []}""", "name")]
    [InlineData("""{"name": "x"}""", "targetGroupIds")]
    [InlineData("""{"name": 5, "targetGroupIds": []}""", "name")]
    [InlineData("""{"name": "x", "targetGroupIds": ["not-a-uuid"]}""", "targetGroupIds[0]")]
    public async Task Create_malformed_bodies_are_400_at_model_binding(string body, string key)
    {
        using var client = Api.As("author");

        using var response = await client.PostAsync(Url, Json(body), TestContext.Current.CancellationToken);

        Assert.Contains(key, Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Reviewer_only_user_cannot_create_403()
    {
        using var response = await Api.SendAsync("reviewer", HttpMethod.Post, Url, new { name = NewName(), targetGroupIds = new[] { host.Web } });

        await Problem.AssertAsync(response, 403, "forbidden");
    }

    [Fact]
    public async Task Get_unknown_playbook_is_404_and_a_malformed_id_does_not_match_the_route()
    {
        using (var missing = await Api.SendAsync("author", HttpMethod.Get, $"{Url}/{Guid.NewGuid()}"))
        {
            await Problem.AssertAsync(missing, 404, "not_found");
        }

        using var malformed = await Api.SendAsync("author", HttpMethod.Get, $"{Url}/not-a-guid");
        await Problem.AssertAsync(malformed, 404, "not_found");
    }

    [Fact]
    public async Task Update_by_owner_changes_name_writes_the_changed_fields_and_touches_updated_at()
    {
        var created = await Api.CreatePlaybookAsync([host.Web], description: "Old");
        var id = created.GetProperty("id").GetGuid();
        var newName = NewName("Renamed");

        using var response = await Api.SendAsync("author", HttpMethod.Put, $"{Url}/{id}", new { name = newName, description = "Old" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(newName, body.GetProperty("name").GetString());
        Assert.True(body.GetProperty("updatedAt").GetDateTimeOffset() > created.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal(1L, await Api.CountAsync(
            """SELECT count(*) FROM audit_events WHERE action = 'playbook.updated' AND playbook_id = @id AND details = '{"changed": ["name"]}'::jsonb""",
            ("id", id)));
    }

    [Fact]
    public async Task Update_without_a_change_writes_nothing()
    {
        var created = await Api.CreatePlaybookAsync([host.Web], description: "Same");
        var id = created.GetProperty("id").GetGuid();
        var updatedAt = await Db.ScalarAsync<DateTime>(Api.ConnectionString, "SELECT updated_at FROM playbooks WHERE id = @id", ("id", id));

        using var response = await Api.SendAsync("author", HttpMethod.Put, $"{Url}/{id}", new { name = created.GetProperty("name").GetString(), description = "Same" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(updatedAt, await Db.ScalarAsync<DateTime>(Api.ConnectionString, "SELECT updated_at FROM playbooks WHERE id = @id", ("id", id)));
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'playbook.updated' AND playbook_id = @id", ("id", id)));
    }

    [Fact]
    public async Task Update_both_fields_by_admin_lists_both_changes()
    {
        var created = await Api.CreatePlaybookAsync([host.Web]);
        var id = created.GetProperty("id").GetGuid();

        using var response = await Api.SendAsync("admin", HttpMethod.Put, $"{Url}/{id}", new { name = NewName("Admin"), description = "New" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1L, await Api.CountAsync(
            """
            SELECT count(*) FROM audit_events WHERE action = 'playbook.updated' AND playbook_id = @id
              AND details = '{"changed": ["name", "description"]}'::jsonb
              AND actor_id = (SELECT user_id FROM user_identities WHERE subject = 'sub-admin')
            """,
            ("id", id)));
    }

    [Fact]
    public async Task Update_by_another_author_is_403_and_invalid_body_by_owner_is_400()
    {
        var id = (await Api.CreatePlaybookAsync([host.Web])).GetProperty("id").GetGuid();

        using (var other = await Api.SendAsync("author2", HttpMethod.Put, $"{Url}/{id}", new { name = "" }))
        {
            await Problem.AssertAsync(other, 403, "forbidden"); // 403 before level 1
        }

        using var invalid = await Api.SendAsync("author", HttpMethod.Put, $"{Url}/{id}", new { name = "", description = new string('x', 2001) });
        Assert.Equal(["description", "name"], Errors(await Problem.AssertAsync(invalid, 400, "validation_failed")).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Archive_by_owner_is_204_then_every_write_is_409_playbook_archived()
    {
        var created = await Api.CreatePlaybookAsync([host.Web]);
        var id = created.GetProperty("id").GetGuid();

        using (var archived = await Api.SendAsync("author", HttpMethod.Delete, $"{Url}/{id}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        }

        var body = await Api.GetPlaybookAsync(id);
        Assert.True(body.GetProperty("isArchived").GetBoolean());
        Assert.Empty(Actions(body));
        Assert.Equal(1L, await Api.CountAsync(
            $"SELECT count(*) FROM audit_events WHERE action = 'playbook.archived' AND playbook_id = @id AND details = '{{}}'::jsonb AND actor_id = {AuthorId}",
            ("id", id)));

        using (var again = await Api.SendAsync("author", HttpMethod.Delete, $"{Url}/{id}"))
        {
            await Problem.AssertAsync(again, 409, "playbook_archived");
        }

        using (var rename = await Api.SendAsync("author", HttpMethod.Put, $"{Url}/{id}", new { name = "" }))
        {
            await Problem.AssertAsync(rename, 409, "playbook_archived"); // 409 before level 1
        }

        var version = await Api.GetVersionAsync(VersionIdOf(created));
        using var save = await Api.SaveAsync(VersionIdOf(created), Body(RowVersionOf(version) + 1, [host.Web]));
        await Problem.AssertAsync(save, 409, "playbook_archived"); // > concurrency_conflict
    }

    [Fact]
    public async Task Archive_by_another_author_is_403_and_by_admin_204()
    {
        var id = (await Api.CreatePlaybookAsync([host.Web])).GetProperty("id").GetGuid();

        using (var other = await Api.SendAsync("author2", HttpMethod.Delete, $"{Url}/{id}"))
        {
            await Problem.AssertAsync(other, 403, "forbidden");
        }

        using var admin = await Api.SendAsync("admin", HttpMethod.Delete, $"{Url}/{id}");
        Assert.Equal(HttpStatusCode.NoContent, admin.StatusCode);
    }

    [Fact]
    public async Task Archive_while_a_version_is_in_review_is_409()
    {
        var created = await Api.CreatePlaybookAsync([host.Web]);
        var id = created.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(created), [host.Web]);

        Assert.Equal(["Update", "CreateDraft"], Actions(await Api.GetPlaybookAsync(id))); // no Archive while InReview
        using var response = await Api.SendAsync("author", HttpMethod.Delete, $"{Url}/{id}");

        await Problem.AssertAsync(response, 409, "playbook_has_version_in_review");
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbooks WHERE id = @id AND is_archived", ("id", id)));
    }

    [Fact]
    public async Task List_pages_filters_and_sorts()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var a = await Api.CreatePlaybookAsync([host.Web], name: $"aaa {tag} 100%");
        var b = await Api.CreatePlaybookAsync([host.Web], name: $"BBB {tag}", description: "matches by description");
        var c = await Api.CreatePlaybookAsync([host.Web], name: $"ccc {tag}");
        await Api.SubmitWithOneTaskAsync(VersionIdOf(c), [host.Web]);
        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"{Url}/{b.GetProperty("id").GetGuid()}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        async Task<JsonElement> ListAsync(string query) => await Api.GetAsync($"{Url}?search={tag}&{query}");
        static string[] Names(JsonElement page) => page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToArray();

        // Archived playbooks are hidden by default.
        var page = await ListAsync("sort=name_asc");
        Assert.Equal([$"aaa {tag} 100%", $"ccc {tag}"], Names(page));
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(["items", "page", "pageSize", "totalCount"], page.EnumerateObject().Select(p => p.Name));

        // Case-insensitive name order, archived included on request.
        Assert.Equal([$"aaa {tag} 100%", $"BBB {tag}", $"ccc {tag}"], Names(await ListAsync("includeArchived=true&sort=name_asc")));
        Assert.Equal([$"ccc {tag}", $"BBB {tag}", $"aaa {tag} 100%"], Names(await ListAsync("includeArchived=true&sort=name_desc")));

        // Status of the latest version.
        Assert.Equal([$"ccc {tag}"], Names(await ListAsync("status=InReview")));
        Assert.Equal([$"aaa {tag} 100%"], Names(await ListAsync("status=Draft")));

        // Paging: page 2 of size 1; out of range → empty items.
        var second = await ListAsync("includeArchived=true&sort=name_asc&page=2&pageSize=1");
        Assert.Equal([$"BBB {tag}"], Names(second));
        Assert.Equal(3, second.GetProperty("totalCount").GetInt32());
        Assert.Empty(Names(await ListAsync("includeArchived=true&page=9&pageSize=1")));

        // The search is literal: '%' does not act as a wildcard; description matches too.
        Assert.Equal([$"aaa {tag} 100%"], Names(await Api.GetAsync($"{Url}?search={Uri.EscapeDataString($"{tag} 100%")}")));
        Assert.Equal([$"BBB {tag}"], Names(await Api.GetAsync($"{Url}?includeArchived=true&search={Uri.EscapeDataString("MATCHES BY DESC")}")));

        // Summary shape: latest version and target groups of the latest version.
        var item = (await ListAsync("status=InReview")).GetProperty("items")[0];
        Assert.Equal(
            ["id", "name", "description", "owner", "targetGroups", "latestVersion", "latestApprovedVersion", "isArchived", "updatedAt"],
            item.EnumerateObject().Select(p => p.Name));
        Assert.Equal("InReview", item.GetProperty("latestVersion").GetProperty("status").GetString());
        Assert.Equal(a.GetProperty("owner").GetProperty("id").GetGuid(), item.GetProperty("owner").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task List_default_order_is_updated_at_descending()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var first = await Api.CreatePlaybookAsync([host.Web], name: $"one {tag}");
        await Api.CreatePlaybookAsync([host.Web], name: $"two {tag}");
        var version = await Api.GetVersionAsync(VersionIdOf(first));
        await Api.SaveOkAsync(VersionIdOf(first), Body(RowVersionOf(version), [host.Web])); // touches "one"

        var page = await Api.GetAsync($"{Url}?search={tag}");

        Assert.Equal([$"one {tag}", $"two {tag}"], page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()));
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("page=abc", "page")]
    [InlineData("sort=name", "sort")]
    [InlineData("status=Done", "status")]
    [InlineData("includeArchived=maybe", "includeArchived")]
    public async Task Invalid_query_values_are_400_keyed_by_the_parameter(string query, string key)
    {
        using var response = await Api.SendAsync("reviewer", HttpMethod.Get, $"{Url}?{query}");

        Assert.Equal([key], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Theory]
    [InlineData("a%00b")]   // NUL: PostgreSQL rejects it in a text parameter
    [InlineData("a%0Ab")]   // other control characters are invalid search text too
    public async Task Search_with_control_characters_is_400_not_a_500(string search)
    {
        using var response = await Api.SendAsync("author", HttpMethod.Get, $"{Url}?search={search}");

        Assert.Equal(["search"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Search_longer_than_100_characters_is_400()
    {
        using var response = await Api.SendAsync("author", HttpMethod.Get, $"{Url}?search={new string('a', 101)}");

        Assert.Equal(["search"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task List_versions_is_newest_first_with_review_time_and_404_for_unknown_playbook()
    {
        var created = await Api.CreatePlaybookAsync([host.Web]);
        var id = created.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(created), [host.Web]);
        await Api.ReviewViaSqlAsync(VersionIdOf(created), "Rejected");
        var v2 = await Api.CreateDraftAsync(id);

        var versions = await Api.GetAsync($"{Url}/{id}/versions", "reviewer");

        Assert.Equal([2, 1], versions.EnumerateArray().Select(v => v.GetProperty("versionNumber").GetInt32()));
        Assert.Equal(["id", "versionNumber", "status", "createdBy", "createdAt", "submittedAt", "reviewedAt"], versions[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(v2.GetProperty("id").GetGuid(), versions[0].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, versions[0].GetProperty("reviewedAt").ValueKind);
        Assert.Equal("Rejected", versions[1].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.String, versions[1].GetProperty("submittedAt").ValueKind);
        Assert.Equal(JsonValueKind.String, versions[1].GetProperty("reviewedAt").ValueKind);
        Assert.Equal("Anna Author", versions[1].GetProperty("createdBy").GetProperty("displayName").GetString());

        using var missing = await Api.SendAsync("author", HttpMethod.Get, $"{Url}/{Guid.NewGuid()}/versions");
        await Problem.AssertAsync(missing, 404, "not_found");
    }
}
