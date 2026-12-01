using System.Net;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary><c>createDraft</c>, <c>getVersion</c> and <c>deleteDraft</c> (B3b criterion 3; workflow.md §2, api.md §3–4).</summary>
public sealed class VersionsTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private PlaybookApi Api => host.Api;

    private static Guid[] GroupIds(JsonElement version)
        => version.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ToArray();

    [Fact]
    public async Task Create_draft_while_a_draft_exists_is_409_draft_already_exists()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);

        using var response = await Api.SendAsync("author2", HttpMethod.Post, $"/api/v1/playbooks/{playbook.GetProperty("id").GetGuid()}/versions");

        await Problem.AssertAsync(response, 409, "draft_already_exists");
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM playbook_versions WHERE playbook_id = @id", ("id", playbook.GetProperty("id").GetGuid())));
    }

    [Fact]
    public async Task Create_draft_copies_the_latest_version_without_archived_groups_renumbered_with_parent_and_next_number()
    {
        var legacy = await Api.CreateGroupAsync();
        var playbook = await Api.CreatePlaybookAsync([host.Database, legacy, host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var v1Id = VersionIdOf(playbook);
        var v1 = await Api.GetVersionAsync(v1Id);
        var saved = await Api.SaveOkAsync(v1Id, new
        {
            targetGroupIds = new[] { host.Database, legacy, host.Web },
            become = true,
            gatherFacts = true,
            tasks = new object[]
            {
                new
                {
                    position = 1,
                    name = "Install",
                    moduleFqcn = Apt,
                    @params = new { name = new[] { "nginx" }, state = "present" },
                    condition = new { fact = "os_family", @operator = "==", value = "Debian" },
                    become = true,
                },
                CommandTask(2, "Check", "nginx -t"),
            },
            rowVersion = RowVersionOf(v1),
        });
        await Api.SubmitViaSqlAsync(v1Id, "# v1\n");
        await Api.ArchiveGroupAsync(legacy);

        using var response = await Api.SendAsync("author2", HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var draft = await ReadAsync(response);
        var draftId = draft.GetProperty("id").GetGuid();
        Assert.Equal($"/api/v1/versions/{draftId}", response.Headers.Location?.OriginalString);
        Assert.Equal(2, draft.GetProperty("versionNumber").GetInt32());
        Assert.Equal(v1Id, draft.GetProperty("parentVersionId").GetGuid());
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal("Bob Author", draft.GetProperty("createdBy").GetProperty("displayName").GetString());
        Assert.True(draft.GetProperty("become").GetBoolean());
        Assert.Equal([host.Database, host.Web], GroupIds(draft)); // archived "legacy" skipped
        Assert.Equal(2L, await Api.CountAsync("SELECT count(*) FROM playbook_version_target_groups WHERE version_id = @id AND position IN (1, 2)", ("id", draftId)));

        // Tasks copied with new ids and the same content.
        var tasks = draft.GetProperty("tasks").EnumerateArray().ToArray();
        var sourceTasks = saved.GetProperty("tasks").EnumerateArray().ToArray();
        Assert.Equal(2, tasks.Length);
        Assert.All(tasks.Zip(sourceTasks), pair => Assert.NotEqual(pair.Second.GetProperty("id").GetGuid(), pair.First.GetProperty("id").GetGuid()));
        Assert.Equal(sourceTasks[0].GetProperty("params").GetRawText(), tasks[0].GetProperty("params").GetRawText());
        Assert.Equal("Debian", tasks[0].GetProperty("condition").GetProperty("value").GetString());
        Assert.True(tasks[0].GetProperty("become").GetBoolean());
        Assert.False(tasks[1].GetProperty("changedWhen").GetBoolean());

        // The source is unchanged and keeps its archived group.
        Assert.Equal([host.Database, legacy, host.Web], GroupIds(await Api.GetVersionAsync(v1Id)));
    }

    [Fact]
    public async Task Version_number_is_max_plus_one_so_a_discarded_number_is_used_again()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        await Api.ReviewViaSqlAsync(VersionIdOf(playbook), "Rejected");

        var v2 = await Api.CreateDraftAsync(playbookId);
        using (var discard = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v2.GetProperty("id").GetGuid()}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, discard.StatusCode);
        }

        var again = await Api.CreateDraftAsync(playbookId);

        Assert.Equal(2, again.GetProperty("versionNumber").GetInt32());
        Assert.NotEqual(v2.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
        Assert.Equal(VersionIdOf(playbook), again.GetProperty("parentVersionId").GetGuid()); // copy of the Rejected v1
    }

    [Fact]
    public async Task Create_draft_checks_404_403_and_409_playbook_archived()
    {
        using (var missing = await Api.SendAsync("author", HttpMethod.Post, $"/api/v1/playbooks/{Guid.NewGuid()}/versions"))
        {
            await Problem.AssertAsync(missing, 404, "not_found");
        }

        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        using (var reviewer = await Api.SendAsync("reviewer", HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions"))
        {
            await Problem.AssertAsync(reviewer, 403, "forbidden");
        }

        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        // The archived playbook still has its Draft: playbook_archived wins over draft_already_exists.
        using var response = await Api.SendAsync("author", HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions");
        await Problem.AssertAsync(response, 409, "playbook_archived");
    }

    [Fact]
    public async Task Get_version_returns_the_version_and_404_for_an_unknown_id()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);

        var version = await Api.GetVersionAsync(VersionIdOf(playbook), "reviewer");

        Assert.Equal(playbook.GetProperty("id").GetGuid(), version.GetProperty("playbookId").GetGuid());
        Assert.Equal(playbook.GetProperty("name").GetString(), version.GetProperty("playbookName").GetString());
        Assert.Equal(JsonValueKind.Null, version.GetProperty("review").ValueKind);
        Assert.Equal(JsonValueKind.Null, version.GetProperty("submittedAt").ValueKind);
        Assert.True(version.GetProperty("rowVersion").GetInt64() > 0);

        using var missing = await Api.SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{Guid.NewGuid()}");
        await Problem.AssertAsync(missing, 404, "not_found");
    }

    [Fact]
    public async Task Get_version_shows_the_review()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        await Api.ReviewViaSqlAsync(VersionIdOf(playbook), "Rejected");

        var review = (await Api.GetVersionAsync(VersionIdOf(playbook))).GetProperty("review");

        Assert.Equal(["id", "versionId", "reviewer", "decision", "comment", "createdAt"], review.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Rejected", review.GetProperty("decision").GetString());
        Assert.Equal("Rita Reviewer", review.GetProperty("reviewer").GetProperty("displayName").GetString());
        Assert.Equal("Please fix.", review.GetProperty("comment").GetString());
    }

    [Fact]
    public async Task Delete_draft_by_author_removes_it_with_children_and_writes_one_event()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        var v2 = await Api.CreateDraftAsync(playbookId);
        var v2Id = v2.GetProperty("id").GetGuid();

        using var response = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v2Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_versions WHERE id = @id", ("id", v2Id)));
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE version_id = @id", ("id", v2Id)));
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_version_target_groups WHERE version_id = @id", ("id", v2Id)));
        Assert.Equal(1L, await Api.CountAsync(
            """
            SELECT count(*) FROM audit_events WHERE action = 'version.draft_deleted' AND entity_id = @id AND version_id = @vid
              AND playbook_id = @pid AND details = '{"versionNumber": 2}'::jsonb
            """,
            ("id", v2Id.ToString()),
            ("vid", v2Id),
            ("pid", playbookId)));
        Assert.Equal(JsonValueKind.Null, (await Api.GetPlaybookAsync(playbookId)).GetProperty("draftVersionId").ValueKind);
    }

    [Fact]
    public async Task Delete_draft_of_another_author_is_403_and_admin_may_delete_it()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        var v2Id = (await Api.CreateDraftAsync(playbook.GetProperty("id").GetGuid())).GetProperty("id").GetGuid();

        using (var other = await Api.SendAsync("author2", HttpMethod.Delete, $"/api/v1/versions/{v2Id}"))
        {
            await Problem.AssertAsync(other, 403, "forbidden");
        }

        using var admin = await Api.SendAsync("admin", HttpMethod.Delete, $"/api/v1/versions/{v2Id}");
        Assert.Equal(HttpStatusCode.NoContent, admin.StatusCode);
    }

    [Fact]
    public async Task Delete_checks_the_state_codes_in_precedence_order()
    {
        // Version 1 → first_version_not_deletable.
        var p1 = await Api.CreatePlaybookAsync([host.Web]);
        using (var first = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{VersionIdOf(p1)}"))
        {
            await Problem.AssertAsync(first, 409, "first_version_not_deletable");
        }

        // A submitted version → version_not_draft.
        await Api.SubmitWithOneTaskAsync(VersionIdOf(p1), [host.Web]);
        using (var submitted = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{VersionIdOf(p1)}"))
        {
            await Problem.AssertAsync(submitted, 409, "version_not_draft");
        }

        // Version 1 of an archived playbook → playbook_archived (api.md §3 example).
        var p2 = await Api.CreatePlaybookAsync([host.Web]);
        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{p2.GetProperty("id").GetGuid()}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        using (var archived = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{VersionIdOf(p2)}"))
        {
            await Problem.AssertAsync(archived, 409, "playbook_archived");
        }

        using var missing = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{Guid.NewGuid()}");
        await Problem.AssertAsync(missing, 404, "not_found");
    }
}
