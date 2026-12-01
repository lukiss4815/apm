using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Operations that check a playbook's state lock its row (database.md §6), so concurrent requests run one after the other.
/// Each race is ordered deterministically with <see cref="HeldLock"/> on the playbook row: waiters are served in arrival
/// order, and a request that did not lock would never wait (the helper would time out).
/// </summary>
public sealed class PlaybookConcurrencyTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private const string LockPlaybook = "SELECT 1 FROM playbooks WHERE id = @id FOR UPDATE";

    private PlaybookApi Api => host.Api;

    [Fact]
    public async Task Two_concurrent_create_drafts_give_one_201_one_409_and_one_event()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        var url = $"/api/v1/playbooks/{playbookId}/versions";

        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var first = Api.SendAsync("author", HttpMethod.Post, url);
        await held.WaitForWaitersAsync(1);
        var second = Api.SendAsync("author2", HttpMethod.Post, url);
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        await Problem.AssertAsync(secondResponse, 409, "draft_already_exists");
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM playbook_versions WHERE playbook_id = @id AND status = 'Draft'", ("id", playbookId)));
        Assert.Equal(1L, await Api.CountAsync(
            "SELECT count(*) FROM audit_events WHERE action = 'version.draft_created' AND playbook_id = @id AND details->>'versionNumber' = '2'",
            ("id", playbookId)));
    }

    [Fact]
    public async Task Save_waiting_behind_an_archive_gets_409_playbook_archived()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var versionId = VersionIdOf(playbook);
        var version = await Api.GetVersionAsync(versionId);

        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var archive = Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}");
        await held.WaitForWaitersAsync(1);
        var save = Api.SaveAsync(versionId, Body(RowVersionOf(version), [host.Web], CommandTask(1, "Too late")));
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var archived = await archive;
        using var saved = await save;
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        await Problem.AssertAsync(saved, 409, "playbook_archived");
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM playbook_tasks WHERE version_id = @id", ("id", versionId)));
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'version.draft_saved' AND version_id = @id", ("id", versionId)));
    }

    [Fact]
    public async Task Two_saves_with_the_same_row_version_give_one_200_one_409_concurrency_conflict_and_one_event()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var versionId = VersionIdOf(playbook);
        var rowVersion = RowVersionOf(await Api.GetVersionAsync(versionId));

        // Both clients read the same rowVersion, then save different content at the same time.
        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var first = Api.SaveAsync(versionId, Body(rowVersion, [host.Web], CommandTask(1, "First writer")));
        await held.WaitForWaitersAsync(1);
        var second = Api.SaveAsync(versionId, Body(rowVersion, [host.Web], CommandTask(1, "Second writer")));
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        await Problem.AssertAsync(secondResponse, 409, "concurrency_conflict");

        var stored = await Api.GetVersionAsync(versionId);
        Assert.Equal(["First writer"], stored.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.Equal(RowVersionOf(await ReadAsync(firstResponse)), RowVersionOf(stored));
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'version.draft_saved' AND version_id = @id", ("id", versionId)));
    }
}
