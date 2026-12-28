using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Host group endpoints (B2; api.md §2, §5; workflow.md §4, §7). The class shares one host and database, so every test
/// uses its own group names.
/// </summary>
public sealed class HostGroupsTests(TestHostFixture host) : IClassFixture<TestHostFixture>
{
    private const string Url = "/api/v1/host-groups";

    private string ConnectionString => host.Factory.ConnectionString;

    private static string NewName() => "hg_" + Guid.NewGuid().ToString("N")[..12];

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static Dictionary<string, string[]> Errors(JsonElement problem)
        => problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    private Task<long> CountAsync(string sql, params (string, object)[] parameters) => Db.ScalarAsync<long>(ConnectionString, sql, parameters);

    private async Task<JsonElement> CreateAsync(string name, string? description = null)
    {
        using var admin = host.Factory.CreateClientAs("admin");
        using var response = await admin.PostAsJsonAsync(Url, new { name, description }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private async Task<JsonElement[]> ListAsync(string user, bool includeArchived = false)
    {
        using var client = host.Factory.CreateClientAs(user);
        return (await client.GetFromJsonAsync<JsonElement[]>($"{Url}?includeArchived={includeArchived.ToString().ToLowerInvariant()}", TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task Admin_creates_a_group_201_with_location_body_and_one_audit_event()
    {
        var name = NewName();
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PostAsJsonAsync(Url, new { name, description = "Web servers" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal($"/api/v1/host-groups/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal(name, body.GetProperty("name").GetString());
        Assert.Equal("Web servers", body.GetProperty("description").GetString());
        Assert.False(body.GetProperty("isArchived").GetBoolean());
        Assert.Equal(["Update", "Archive"], body.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(["id", "name", "description", "isArchived", "allowedActions"], body.EnumerateObject().Select(p => p.Name));

        const string AdminId = "(SELECT user_id FROM user_identities WHERE subject = 'sub-admin')";
        Assert.Equal(1L, await CountAsync($"SELECT count(*) FROM host_groups WHERE id = @id AND name = @name AND created_by = {AdminId}", ("id", id), ("name", name)));
        Assert.Equal(1L, await CountAsync(
            $"""
            SELECT count(*) FROM audit_events
            WHERE action = 'host_group.created' AND entity_type = 'host_group' AND entity_id = @id
              AND actor_id = {AdminId} AND details = jsonb_build_object('name', @name::text)
            """,
            ("id", id.ToString()), ("name", name)));
    }

    [Fact]
    public async Task Description_is_optional_and_null_when_absent()
    {
        var body = await CreateAsync(NewName());

        Assert.Equal(JsonValueKind.Null, body.GetProperty("description").ValueKind);
    }

    [Theory]
    [InlineData("author")]
    [InlineData("reviewer")]
    [InlineData("lead")]
    public async Task Non_admin_cannot_create_403(string user)
    {
        var name = NewName();
        using var client = host.Factory.CreateClientAs(user);

        using var response = await client.PostAsJsonAsync(Url, new { name }, TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 403, "forbidden");
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM host_groups WHERE name = @name", ("name", name)));
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ungrouped")]
    [InlineData("localhost")]
    public async Task Reserved_names_are_400_on_name(string name)
    {
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PostAsJsonAsync(Url, new { name }, TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["name"], errors.Keys);
        Assert.Equal([$"The name '{name}' is reserved by Ansible."], errors["name"]);
    }

    [Theory]
    [InlineData("""{"name": "Web"}""", "name")]
    [InlineData("""{"name": "1web"}""", "name")]
    [InlineData("""{"name": "web-servers"}""", "name")]
    [InlineData("""{"name": "{{x}}"}""", "name")]
    [InlineData("""{"name": ""}""", "name")]
    [InlineData("""{"description": "no name"}""", "name")]
    [InlineData("""{"name": 5}""", "name")]
    public async Task Malformed_create_bodies_are_400_with_the_field_key(string body, string key)
    {
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PostAsync(Url, Json(body), TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal([key], errors.Keys);
    }

    [Fact]
    public async Task Description_over_500_characters_is_400()
    {
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PostAsJsonAsync(Url, new { name = NewName(), description = new string('x', 501) }, TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["description"], errors.Keys);
    }

    /// <summary>#41: the limit is 500 Unicode code points (contract, PostgreSQL <c>length()</c>), not UTF-16 units.</summary>
    [Theory]
    [InlineData("x")]
    [InlineData("🚀")] // two UTF-16 units, one code point
    public async Task Description_limit_is_500_code_points_on_create_and_update(string character)
    {
        var longest = string.Concat(Enumerable.Repeat(character, 500));
        var tooLong = longest + character;
        var name = NewName();
        using var admin = host.Factory.CreateClientAs("admin");

        using (var create = await admin.PostAsJsonAsync(Url, new { name, description = tooLong }, TestContext.Current.CancellationToken))
        {
            var errors = Errors(await Problem.AssertAsync(create, 400, "validation_failed"));
            Assert.Equal(["description"], errors.Keys);
            Assert.Equal(["The description must be at most 500 characters."], errors["description"]);
        }

        var group = await CreateAsync(name, longest);
        var id = group.GetProperty("id").GetGuid();
        Assert.Equal(longest, group.GetProperty("description").GetString());

        using (var update = await admin.PutAsJsonAsync($"{Url}/{id}", new { description = tooLong }, TestContext.Current.CancellationToken))
        {
            Assert.Equal(["description"], Errors(await Problem.AssertAsync(update, 400, "validation_failed")).Keys);
        }

        var other = "y" + string.Concat(Enumerable.Repeat(character, 499));
        using var saved = await admin.PutAsJsonAsync($"{Url}/{id}", new { description = other }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM host_groups WHERE id = @id AND length(description) = 500", ("id", id)));
    }

    /// <summary>#41: the rules of a playbook description – never a 500 from PostgreSQL and nothing stored.</summary>
    [Theory]
    [InlineData("\\u0000")]
    [InlineData("a\\u0000b")]
    [InlineData("a\\u001bb")]
    [InlineData("a\\u0085b")]
    [InlineData("a\\ud800b")]
    [InlineData("a\\udc00")]
    public async Task Control_characters_and_unpaired_surrogates_in_the_description_are_400_never_500(string escaped)
    {
        var name = NewName();
        var id = (await CreateAsync(NewName(), "Old")).GetProperty("id").GetGuid();
        using var admin = host.Factory.CreateClientAs("admin");

        using var create = await admin.PostAsync(Url, Json($$"""{"name": "{{name}}", "description": "{{escaped}}"}"""), TestContext.Current.CancellationToken);
        using var update = await admin.PutAsync($"{Url}/{id}", Json($$"""{"description": "{{escaped}}"}"""), TestContext.Current.CancellationToken);

        Assert.Equal((400, 400), ((int)create.StatusCode, (int)update.StatusCode));
        Assert.Equal(["description"], Errors(await Problem.AssertAsync(create, 400, "validation_failed")).Keys);
        Assert.Equal(["description"], Errors(await Problem.AssertAsync(update, 400, "validation_failed")).Keys);
        Assert.Equal(0L, await CountAsync("SELECT count(*) FROM host_groups WHERE name = @name", ("name", name)));
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM host_groups WHERE id = @id AND description = 'Old'", ("id", id)));
    }

    [Fact]
    public async Task Line_breaks_and_tabs_in_the_description_are_stored_as_sent()
    {
        const string description = "First\r\nsecond\tline\n";

        Assert.Equal(description, (await CreateAsync(NewName(), description)).GetProperty("description").GetString());
    }

    [Fact]
    public async Task Duplicate_name_is_409_host_group_name_taken_also_for_an_archived_group()
    {
        var name = NewName();
        var group = await CreateAsync(name);
        using var admin = host.Factory.CreateClientAs("admin");

        using var duplicate = await admin.PostAsJsonAsync(Url, new { name }, TestContext.Current.CancellationToken);
        await Problem.AssertAsync(duplicate, 409, "host_group_name_taken");

        using var archive = await admin.DeleteAsync($"{Url}/{group.GetProperty("id").GetGuid()}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        using var afterArchive = await admin.PostAsJsonAsync(Url, new { name }, TestContext.Current.CancellationToken);
        await Problem.AssertAsync(afterArchive, 409, "host_group_name_taken");

        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM host_groups WHERE name = @name", ("name", name)));
    }

    [Fact]
    public async Task Concurrent_creates_of_one_name_give_one_201_and_409s()
    {
        var name = NewName();
        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            using var admin = host.Factory.CreateClientAs("admin");
            using var response = await admin.PostAsJsonAsync(Url, new { name }, TestContext.Current.CancellationToken);
            if (response.StatusCode != HttpStatusCode.Created)
            {
                await Problem.AssertAsync(response, 409, "host_group_name_taken");
            }

            return response.StatusCode;
        });

        var statuses = await Task.WhenAll(tasks);

        Assert.Single(statuses, s => s == HttpStatusCode.Created);
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM host_groups WHERE name = @name", ("name", name)));
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'host_group.created' AND details->>'name' = @name", ("name", name)));
    }

    [Fact]
    public async Task Update_changes_only_the_description_and_ignores_name()
    {
        var name = NewName();
        var id = (await CreateAsync(name, "Old")).GetProperty("id").GetGuid();
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PutAsJsonAsync($"{Url}/{id}", new { name = "renamed", description = "New" }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(name, body.GetProperty("name").GetString());
        Assert.Equal("New", body.GetProperty("description").GetString());
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM host_groups WHERE id = @id AND name = @name AND description = 'New'", ("id", id), ("name", name)));
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'host_group.updated' AND entity_id = @id AND details->>'name' = @name",
            ("id", id.ToString()), ("name", name)));
    }

    [Theory]
    [InlineData("Same", """{"description": "Same"}""")]
    [InlineData(null, """{"description": null}""")]
    [InlineData(null, "{}")]
    public async Task Update_with_the_current_description_writes_nothing(string? description, string body)
    {
        var name = NewName();
        var id = (await CreateAsync(name, description)).GetProperty("id").GetGuid();
        // xmin changes on every UPDATE of the row, so an unchanged xmin proves that nothing was written.
        const string RowState = "SELECT updated_at::text || '/' || xmin::text FROM host_groups WHERE id = @id";
        var before = await Db.ScalarAsync<string>(ConnectionString, RowState, ("id", id));
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PutAsync($"{Url}/{id}", Json(body), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var group = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(description, group.GetProperty("description").GetString());
        Assert.Equal(["Update", "Archive"], group.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(before, await Db.ScalarAsync<string>(ConnectionString, RowState, ("id", id)));
        Assert.Equal(0L, await CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'host_group.updated' AND entity_id = @id", ("id", id.ToString())));
    }

    [Fact]
    public async Task An_archived_group_is_409_even_with_the_current_description()
    {
        var id = (await CreateAsync(NewName(), "Same")).GetProperty("id").GetGuid();
        using var admin = host.Factory.CreateClientAs("admin");
        using (var archive = await admin.DeleteAsync($"{Url}/{id}", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        using var response = await admin.PutAsJsonAsync($"{Url}/{id}", new { description = "Same" }, TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 409, "host_group_archived");
    }

    [Fact]
    public async Task Update_with_an_empty_object_clears_the_description()
    {
        var id = (await CreateAsync(NewName(), "Old")).GetProperty("id").GetGuid();
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PutAsync($"{Url}/{id}", Json("{}"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("description").ValueKind);
    }

    [Fact]
    public async Task Update_and_archive_of_an_unknown_or_malformed_id_are_404()
    {
        using var admin = host.Factory.CreateClientAs("admin");

        using var unknownPut = await admin.PutAsJsonAsync($"{Url}/{Guid.NewGuid()}", new { description = "x" }, TestContext.Current.CancellationToken);
        using var unknownDelete = await admin.DeleteAsync($"{Url}/{Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var malformedPut = await admin.PutAsJsonAsync($"{Url}/not-a-guid", new { description = "x" }, TestContext.Current.CancellationToken);
        using var malformedDelete = await admin.DeleteAsync($"{Url}/not-a-guid", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(unknownPut, 404, "not_found");
        await Problem.AssertAsync(unknownDelete, 404, "not_found");
        await Problem.AssertAsync(malformedPut, 404, "not_found");
        await Problem.AssertAsync(malformedDelete, 404, "not_found");
    }

    [Fact]
    public async Task A_malformed_body_wins_over_an_unknown_id()
    {
        using var admin = host.Factory.CreateClientAs("admin");

        using var response = await admin.PutAsJsonAsync($"{Url}/{Guid.NewGuid()}", new { description = new string('x', 501) }, TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["description"], errors.Keys);
    }

    [Fact]
    public async Task Archive_204_writes_audit_hides_the_group_and_blocks_further_changes()
    {
        var name = NewName();
        var id = (await CreateAsync(name)).GetProperty("id").GetGuid();
        using var admin = host.Factory.CreateClientAs("admin");

        using var archive = await admin.DeleteAsync($"{Url}/{id}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        Assert.Equal(0, archive.Content.Headers.ContentLength ?? 0);
        Assert.Equal(1L, await CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'host_group.archived' AND entity_id = @id AND details->>'name' = @name",
            ("id", id.ToString()), ("name", name)));

        Assert.DoesNotContain(await ListAsync("admin"), g => g.GetProperty("name").GetString() == name);
        var archived = Assert.Single(await ListAsync("admin", includeArchived: true), g => g.GetProperty("name").GetString() == name);
        Assert.True(archived.GetProperty("isArchived").GetBoolean());
        Assert.Empty(archived.GetProperty("allowedActions").EnumerateArray());

        using var update = await admin.PutAsJsonAsync($"{Url}/{id}", new { description = "x" }, TestContext.Current.CancellationToken);
        using var again = await admin.DeleteAsync($"{Url}/{id}", TestContext.Current.CancellationToken);
        await Problem.AssertAsync(update, 409, "host_group_archived");
        await Problem.AssertAsync(again, 409, "host_group_archived");
        Assert.Equal(0L, await CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'host_group.updated' AND entity_id = @id", ("id", id.ToString())));
    }

    [Theory]
    [InlineData("author")]
    [InlineData("reviewer")]
    public async Task Non_admin_cannot_update_or_archive_403(string user)
    {
        var id = (await CreateAsync(NewName())).GetProperty("id").GetGuid();
        using var client = host.Factory.CreateClientAs(user);

        using var update = await client.PutAsJsonAsync($"{Url}/{id}", new { description = "x" }, TestContext.Current.CancellationToken);
        using var archive = await client.DeleteAsync($"{Url}/{id}", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(update, 403, "forbidden");
        await Problem.AssertAsync(archive, 403, "forbidden");
    }

    [Fact]
    public async Task List_is_sorted_by_name_and_allowed_actions_depend_on_the_role()
    {
        var names = new[] { "zz_" + NewName(), "aa_" + NewName(), "mm_" + NewName() };
        foreach (var name in names)
        {
            await CreateAsync(name);
        }

        var asAdmin = await ListAsync("admin");
        var asAuthor = await ListAsync("author");

        var adminNames = asAdmin.Select(g => g.GetProperty("name").GetString()!).ToList();
        Assert.Equal(adminNames.Order(StringComparer.Ordinal), adminNames);
        Assert.All(names, n => Assert.Contains(n, adminNames));
        Assert.All(asAdmin, g => Assert.Equal(["Update", "Archive"], g.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString())));
        Assert.All(asAuthor, g => Assert.Empty(g.GetProperty("allowedActions").EnumerateArray()));
        Assert.Equal(adminNames, asAuthor.Select(g => g.GetProperty("name").GetString()!));
    }

    [Fact]
    public async Task There_is_no_get_per_group_405()
    {
        var id = (await CreateAsync(NewName())).GetProperty("id").GetGuid();
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync($"{Url}/{id}", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 405, "method_not_allowed");
    }

    [Fact]
    public async Task An_invalid_include_archived_value_is_400()
    {
        using var client = host.Factory.CreateClientAs("author");

        using var response = await client.GetAsync($"{Url}?includeArchived=maybe", TestContext.Current.CancellationToken);

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["includeArchived"], errors.Keys);
    }
}
