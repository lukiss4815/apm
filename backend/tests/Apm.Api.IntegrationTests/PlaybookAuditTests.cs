using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// B3b criterion 8: every B3 write operation writes exactly its audit events of workflow.md §7 (create playbook: two; an
/// update without a change: none), counted over the whole history of one playbook.
/// </summary>
public sealed class PlaybookAuditTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private PlaybookApi Api => host.Api;

    private async Task<string[]> ActionsOfAsync(Guid playbookId)
    {
        var list = await Db.ScalarAsync<string[]>(
            Api.ConnectionString,
            "SELECT coalesce(array_agg(action ORDER BY occurred_at, action), '{}') FROM audit_events WHERE playbook_id = @id",
            ("id", playbookId));
        return list;
    }

    [Fact]
    public async Task Each_operation_writes_exactly_its_events()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var v1 = VersionIdOf(playbook);
        Assert.Equal(["playbook.created", "version.draft_created"], await ActionsOfAsync(playbookId));
        Assert.Equal(1L, await Api.CountAsync(
            """
            SELECT count(*) FROM audit_events WHERE action = 'playbook.created' AND entity_type = 'playbook' AND entity_id = @id
              AND playbook_id = @pid AND version_id IS NULL AND details = jsonb_build_object('name', @name::text)
            """,
            ("id", playbookId.ToString()),
            ("pid", playbookId),
            ("name", playbook.GetProperty("name").GetString()!)));
        Assert.Equal(1L, await Api.CountAsync(
            """
            SELECT count(*) FROM audit_events WHERE action = 'version.draft_created' AND entity_type = 'version' AND entity_id = @id
              AND version_id = @vid AND details = '{"versionNumber": 1, "parentVersionId": null}'::jsonb
            """,
            ("id", v1.ToString()),
            ("vid", v1)));

        // Reads and previews write nothing.
        _ = await Api.GetPlaybookAsync(playbookId);
        _ = await Api.GetVersionAsync(v1);
        _ = await Api.GetAsync($"/api/v1/playbooks/{playbookId}/versions");
        using (var preview = await Api.SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{v1}/preview", new { targetGroupIds = new[] { host.Web }, become = false, gatherFacts = true, tasks = Array.Empty<object>() }))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        }

        using (var draftDownload = await Api.SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{v1}/yaml"))
        {
            Assert.Equal(HttpStatusCode.OK, draftDownload.StatusCode);
        }

        // Update without a change: no event. With a change: one.
        using (var same = await Api.SendAsync("author", HttpMethod.Put, $"/api/v1/playbooks/{playbookId}", new { name = playbook.GetProperty("name").GetString() }))
        {
            Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        }

        using (var rename = await Api.SendAsync("author", HttpMethod.Put, $"/api/v1/playbooks/{playbookId}", new { name = NewName("Renamed") }))
        {
            Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        }

        // Save: one event; failed saves (409, 400): none.
        var version = await Api.GetVersionAsync(v1);
        await Api.SaveOkAsync(v1, Body(RowVersionOf(version), [host.Web], CommandTask(1, "Uptime")));
        using (var stale = await Api.SaveAsync(v1, Body(RowVersionOf(version), [host.Web])))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        }

        using (var invalid = await Api.SaveAsync(v1, Body(RowVersionOf(await Api.GetVersionAsync(v1)), [host.Web], CommandTask(1, ""))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        await Api.SubmitViaSqlAsync(v1, "# v1\n");
        await Api.ReviewViaSqlAsync(v1);

        // Approved download: one event.
        using (var approvedDownload = await Api.SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{v1}/yaml"))
        {
            Assert.Equal(HttpStatusCode.OK, approvedDownload.StatusCode);
        }

        // Create Draft: one; a second (409): none. Discard: one.
        var v2 = (await Api.CreateDraftAsync(playbookId)).GetProperty("id").GetGuid();
        using (var second = await Api.SendAsync("author", HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions"))
        {
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }

        using (var discard = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v2}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, discard.StatusCode);
        }

        // Archive: one; again (409): none.
        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        using (var again = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        }

        // Submit and review were produced by SQL here (B4/B5), so they wrote no events.
        Assert.Equal(
            [
                "playbook.created", "version.draft_created",
                "playbook.updated",
                "version.draft_saved",
                "version.downloaded",
                "version.draft_created",
                "version.draft_deleted",
                "playbook.archived",
            ],
            await ActionsOfAsync(playbookId));
    }
}
