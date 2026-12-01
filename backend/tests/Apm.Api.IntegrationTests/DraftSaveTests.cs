using System.Net.Http.Json;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// <c>updateDraft</c> (B3b criteria 1 and 2; api.md §3–4, database.md §6): order of checks, optimistic concurrency, full
/// replace of tasks and target groups (diff), normalized params, reordering with the deferrable position constraints.
/// </summary>
public sealed class DraftSaveTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private PlaybookApi Api => host.Api;

    private static Dictionary<string, string[]> Errors(JsonElement problem)
        => problem.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;

    private async Task<(Guid PlaybookId, Guid VersionId, JsonElement Version)> NewDraftAsync(params Guid[] groups)
    {
        var playbook = await Api.CreatePlaybookAsync(groups.Length == 0 ? [host.Web] : groups);
        var versionId = VersionIdOf(playbook);
        return (playbook.GetProperty("id").GetGuid(), versionId, await Api.GetVersionAsync(versionId));
    }

    [Fact]
    public async Task Save_replaces_content_and_returns_the_saved_version_with_a_new_row_version()
    {
        var (_, versionId, version) = await NewDraftAsync();

        var saved = await Api.SaveOkAsync(versionId, new
        {
            targetGroupIds = new[] { host.Database, host.Web },
            become = true,
            gatherFacts = true,
            tasks = new object[] { AptTask(1, "Install nginx"), CommandTask(2, "Check", "nginx -t") },
            rowVersion = RowVersionOf(version),
        });

        Assert.NotEqual(RowVersionOf(version), RowVersionOf(saved));
        Assert.True(saved.GetProperty("become").GetBoolean());
        Assert.Equal(["database", "web"], saved.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        Assert.Equal(["Install nginx", "Check"], saved.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal([1, 2], saved.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("position").GetInt32()));
        Assert.Equal("NotRun", saved.GetProperty("validation").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, saved.GetProperty("validation").GetProperty("checkedAt").ValueKind);

        // A GET returns the same state and token.
        var reloaded = await Api.GetVersionAsync(versionId);
        Assert.Equal(RowVersionOf(saved), RowVersionOf(reloaded));
        Assert.Equal(2, reloaded.GetProperty("tasks").GetArrayLength());
    }

    [Fact]
    public async Task Stale_row_version_is_409_concurrency_conflict()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var stale = RowVersionOf(version);
        await Api.SaveOkAsync(versionId, Body(stale, [host.Web], CommandTask(1, "First")));

        using var response = await Api.SaveAsync(versionId, Body(stale, [host.Web], CommandTask(1, "Second")));

        await Problem.AssertAsync(response, 409, "concurrency_conflict");
        Assert.Equal("First", (await Api.GetVersionAsync(versionId)).GetProperty("tasks")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Stale_row_version_wins_over_a_level_1_error()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var stale = RowVersionOf(version);
        await Api.SaveOkAsync(versionId, Body(stale, [host.Web], CommandTask(1, "First")));

        // An empty task name is a level-1 error (400) – the stale token is rejected before level 1 (api.md §3).
        using var response = await Api.SaveAsync(versionId, Body(stale, [host.Web], CommandTask(1, "")));

        await Problem.AssertAsync(response, 409, "concurrency_conflict");
    }

    [Fact]
    public async Task Level_1_error_with_a_current_row_version_is_400_with_the_field_key()
    {
        var (_, versionId, version) = await NewDraftAsync();

        using var response = await Api.SaveAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "")));

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["tasks[0].name"], errors.Keys);
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE version_id = @id", ("id", versionId)));
    }

    [Fact]
    public async Task Saving_only_a_task_change_bumps_the_row_version()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var first = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "Uptime")));
        var taskId = first.GetProperty("tasks")[0].GetProperty("id").GetGuid();

        // Same settings and groups; only the task name changes.
        var second = await Api.SaveOkAsync(versionId, Body(RowVersionOf(first), [host.Web], CommandTask(1, "Uptime now", id: taskId)));

        Assert.NotEqual(RowVersionOf(first), RowVersionOf(second));
        Assert.Equal(taskId, second.GetProperty("tasks")[0].GetProperty("id").GetGuid());
        Assert.Equal(RowVersionOf(second), RowVersionOf(await Api.GetVersionAsync(versionId)));
    }

    [Fact]
    public async Task Saving_the_unchanged_content_still_bumps_the_row_version()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var first = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web]));

        var second = await Api.SaveOkAsync(versionId, Body(RowVersionOf(first), [host.Web]));

        Assert.NotEqual(RowVersionOf(first), RowVersionOf(second));
    }

    [Fact]
    public async Task Swapping_task_positions_keeps_ids_and_saves_without_constraint_errors()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "A"), CommandTask(2, "B"), CommandTask(3, "C")));
        var ids = saved.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToArray();

        var swapped = await Api.SaveOkAsync(versionId, Body(
            RowVersionOf(saved),
            [host.Web],
            CommandTask(1, "C", id: ids[2]),
            CommandTask(2, "B", id: ids[1]),
            CommandTask(3, "A", id: ids[0])));

        Assert.Equal([ids[2], ids[1], ids[0]], swapped.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()));
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE id = @id AND position = 3 AND name = 'A'", ("id", ids[0])));
    }

    [Fact]
    public async Task Swapping_target_groups_keeps_their_rows_and_saves_without_constraint_errors()
    {
        var (_, versionId, version) = await NewDraftAsync(host.Web, host.Database);

        var swapped = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Database, host.Web]));

        Assert.Equal(["database", "web"], swapped.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        Assert.Equal(1L, await Api.CountAsync(
            "SELECT count(*) FROM playbook_version_target_groups WHERE version_id = @v AND group_id = @g AND position = 1",
            ("v", versionId),
            ("g", host.Database)));
    }

    [Fact]
    public async Task A_draft_that_keeps_an_archived_group_can_be_saved()
    {
        var legacy = await Api.CreateGroupAsync();
        var (_, versionId, version) = await NewDraftAsync(legacy, host.Web);
        await Api.ArchiveGroupAsync(legacy);

        // The kept group keeps its row (no INSERT → pvtg_group_active does not fire); its position changes.
        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web, legacy], CommandTask(1, "Uptime")));

        Assert.Equal([host.Web, legacy], saved.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Adding_an_archived_group_the_draft_does_not_have_is_400_on_target_group_ids()
    {
        var archived = await Api.CreateGroupAsync();
        await Api.ArchiveGroupAsync(archived);
        var (_, versionId, version) = await NewDraftAsync();

        using var response = await Api.SaveAsync(versionId, Body(RowVersionOf(version), [host.Web, archived]));

        Assert.Equal(["targetGroupIds"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Tasks_not_sent_are_deleted_and_tasks_without_id_are_new()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "Keep"), CommandTask(2, "Drop")));
        var keep = saved.GetProperty("tasks")[0].GetProperty("id").GetGuid();
        var drop = saved.GetProperty("tasks")[1].GetProperty("id").GetGuid();

        var next = await Api.SaveOkAsync(versionId, Body(RowVersionOf(saved), [host.Web], CommandTask(1, "New"), CommandTask(2, "Keep", id: keep)));

        var ids = next.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(keep, ids[1]);
        Assert.DoesNotContain(drop, ids);
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE id = @id", ("id", drop)));
        Assert.Equal(2L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE version_id = @id", ("id", versionId)));
    }

    [Fact]
    public async Task Unknown_foreign_and_repeated_task_ids_are_400_on_the_task_id()
    {
        var (_, otherVersionId, otherVersion) = await NewDraftAsync();
        var other = await Api.SaveOkAsync(otherVersionId, Body(RowVersionOf(otherVersion), [host.Web], CommandTask(1, "Other")));
        var foreignId = other.GetProperty("tasks")[0].GetProperty("id").GetGuid();

        var (_, versionId, version) = await NewDraftAsync();
        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "Mine")));
        var mine = saved.GetProperty("tasks")[0].GetProperty("id").GetGuid();

        using var response = await Api.SaveAsync(versionId, Body(
            RowVersionOf(saved),
            [host.Web],
            CommandTask(1, "Unknown", id: Guid.NewGuid()),
            CommandTask(2, "Foreign", id: foreignId),
            CommandTask(3, "Mine", id: mine),
            CommandTask(4, "Mine again", id: mine)));

        var errors = Errors(await Problem.AssertAsync(response, 400, "validation_failed"));
        Assert.Equal(["tasks[0].id", "tasks[1].id", "tasks[3].id"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Stored_params_are_the_normalized_ones()
    {
        var (_, versionId, version) = await NewDraftAsync();

        var saved = await Api.SaveOkAsync(versionId, Body(
            RowVersionOf(version),
            [host.Web],
            new
            {
                position = 1,
                name = "Shell lines",
                moduleFqcn = PlaybookApi.Command,
                @params = new { cmd = "echo a\r\necho b", chdir = "", creates = (string?)null },
                changedWhen = false,
            }));

        Assert.Equal("""{"cmd":"echo a\necho b"}""", saved.GetProperty("tasks")[0].GetProperty("params").GetRawText());
        Assert.Equal(1L, await Api.CountAsync(
            """SELECT count(*) FROM playbook_tasks WHERE version_id = @id AND params = '{"cmd": "echo a\necho b"}'::jsonb""",
            ("id", versionId)));
    }

    [Fact]
    public async Task Save_sets_updated_at_of_version_and_playbook_and_writes_one_draft_saved_event()
    {
        var (playbookId, versionId, version) = await NewDraftAsync();
        var before = await Api.GetPlaybookAsync(playbookId);

        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "A"), CommandTask(2, "B")));

        Assert.True(saved.GetProperty("updatedAt").GetDateTimeOffset() > version.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.True((await Api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetDateTimeOffset() > before.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal(1L, await Api.CountAsync(
            """
            SELECT count(*) FROM audit_events
            WHERE action = 'version.draft_saved' AND entity_type = 'version' AND entity_id = @id
              AND version_id = @vid AND playbook_id = @pid AND details = '{"taskCount": 2}'::jsonb
              AND actor_id = (SELECT user_id FROM user_identities WHERE subject = 'sub-author')
            """,
            ("id", versionId.ToString()),
            ("vid", versionId),
            ("pid", playbookId)));
    }

    [Fact]
    public async Task Order_of_checks_404_then_403_then_409()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var body = Body(RowVersionOf(version), [host.Web]);

        using (var missing = await Api.SaveAsync(Guid.NewGuid(), body))
        {
            await Problem.AssertAsync(missing, 404, "not_found");
        }

        // Another Author is not the version author (403 before the stale-token 409).
        using (var other = await Api.SaveAsync(versionId, Body(RowVersionOf(version) + 1, [host.Web]), "author2"))
        {
            await Problem.AssertAsync(other, 403, "forbidden");
        }

        // A Reviewer-only user lacks the Author role (policy, step 1b).
        using (var reviewer = await Api.SaveAsync(versionId, body, "reviewer"))
        {
            await Problem.AssertAsync(reviewer, 403, "forbidden");
        }
    }

    [Fact]
    public async Task Submitted_version_with_a_stale_row_version_is_409_version_not_draft()
    {
        var (_, versionId, _) = await NewDraftAsync();
        await Api.SubmitWithOneTaskAsync(versionId, [host.Web]);
        var submitted = await Api.GetVersionAsync(versionId);

        using var response = await Api.SaveAsync(versionId, Body(RowVersionOf(submitted) + 1, [host.Web]));

        await Problem.AssertAsync(response, 409, "version_not_draft");
    }

    [Theory]
    [InlineData("""{"targetGroupIds": [], "become": false, "gatherFacts": true, "tasks": []}""", "rowVersion")]
    [InlineData("""{"targetGroupIds": [], "become": "no", "gatherFacts": true, "tasks": [], "rowVersion": 1}""", "become")]
    [InlineData("""{"targetGroupIds": [], "become": false, "gatherFacts": true, "tasks": [{"position": 1, "moduleFqcn": "x", "params": {}}], "rowVersion": 1}""", "tasks[0].name")]
    public async Task Malformed_bodies_are_400_at_model_binding(string body, string key)
    {
        var (_, versionId, _) = await NewDraftAsync();
        using var client = Api.As("author");

        using var response = await client.PutAsync($"/api/v1/versions/{versionId}", new StringContent(body, System.Text.Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);

        Assert.Contains(key, Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Module_name_with_a_nul_character_is_400_on_the_module_key_not_a_500()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var body = new
        {
            targetGroupIds = new[] { host.Web },
            become = false,
            gatherFacts = true,
            tasks = new[] { new { position = 1, name = "Odd module", moduleFqcn = "a\0b", @params = new { } } },
            rowVersion = RowVersionOf(version),
        };

        using var response = await Api.SaveAsync(versionId, body);

        Assert.Equal(["tasks[0].moduleFqcn"], Errors(await Problem.AssertAsync(response, 400, "validation_failed")).Keys);
    }

    [Fact]
    public async Task Response_has_the_contract_properties_in_order()
    {
        var (_, versionId, version) = await NewDraftAsync();
        var saved = await Api.SaveOkAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "A")));

        Assert.Equal(
            ["id", "playbookId", "playbookName", "versionNumber", "parentVersionId", "status", "targetGroups", "become", "gatherFacts", "tasks",
             "createdBy", "createdAt", "updatedAt", "submittedAt", "review", "validation", "allowedActions", "rowVersion"],
            saved.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["id", "position", "name", "moduleFqcn", "params", "condition", "become", "changedWhen"],
            saved.GetProperty("tasks")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Anna Author", saved.GetProperty("createdBy").GetProperty("displayName").GetString());
    }
}
