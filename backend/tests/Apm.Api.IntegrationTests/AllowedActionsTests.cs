using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// <c>allowedActions</c> of versions (Edit, Validate, Delete, Download; Submit since B4) and playbooks (Update, Archive,
/// CreateDraft) – B3b criterion 7, api.md §5. Validate goes with Edit; Submit additionally needs Passed, ≥ 1 task and no
/// archived target group (ValidationTests, SubmitTests). The complete table incl. Review (B5) is in
/// <see cref="AllowedActionsMatrixTests"/>. Users: author (Author), author2 (another Author), admin (Admin+Author+Reviewer), reviewer (Reviewer only).
/// </summary>
public sealed class AllowedActionsTests(PlaybookHostFixture host) : IClassFixture<PlaybookHostFixture>
{
    private PlaybookApi Api => host.Api;

    private async Task<string[]> VersionActionsAsync(Guid versionId, string user) => Actions(await Api.GetVersionAsync(versionId, user));

    private async Task<string[]> PlaybookActionsAsync(Guid playbookId, string user) => Actions(await Api.GetPlaybookAsync(playbookId, user));

    [Fact]
    public async Task Draft_v1_of_the_author()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var v1 = VersionIdOf(playbook);

        // Version: v1 cannot be deleted, so the author gets Edit + Validate + Download only (no task → no Submit).
        Assert.Equal(["Edit", "Validate", "Download"], await VersionActionsAsync(v1, "author"));
        Assert.Equal(["Download"], await VersionActionsAsync(v1, "author2"));
        Assert.Equal(["Download"], await VersionActionsAsync(v1, "admin"));
        Assert.Equal(["Download"], await VersionActionsAsync(v1, "reviewer"));

        // Playbook: a Draft exists → no CreateDraft for anyone.
        Assert.Equal(["Update", "Archive"], await PlaybookActionsAsync(playbookId, "author"));
        Assert.Empty(await PlaybookActionsAsync(playbookId, "author2"));
        Assert.Equal(["Update", "Archive"], await PlaybookActionsAsync(playbookId, "admin"));
        Assert.Empty(await PlaybookActionsAsync(playbookId, "reviewer"));
    }

    [Fact]
    public async Task Draft_v2_and_a_version_in_review()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        var v1 = VersionIdOf(playbook);
        await Api.SubmitWithOneTaskAsync(v1, [host.Web]);

        // v1 InReview, no Draft: CreateDraft for every Author; no Archive while InReview.
        Assert.Equal(["Update", "CreateDraft"], await PlaybookActionsAsync(playbookId, "author"));
        Assert.Equal(["CreateDraft"], await PlaybookActionsAsync(playbookId, "author2"));
        Assert.Equal(["Update", "CreateDraft"], await PlaybookActionsAsync(playbookId, "admin"));
        Assert.Empty(await PlaybookActionsAsync(playbookId, "reviewer"));
        Assert.Equal(["Download"], await VersionActionsAsync(v1, "author")); // InReview: immutable

        var v2 = (await Api.CreateDraftAsync(playbookId, "author")).GetProperty("id").GetGuid();

        Assert.Equal(["Edit", "Validate", "Delete", "Download"], await VersionActionsAsync(v2, "author"));
        Assert.Equal(["Download"], await VersionActionsAsync(v2, "author2"));
        Assert.Equal(["Delete", "Download"], await VersionActionsAsync(v2, "admin")); // Admin may discard, not edit
        Assert.Equal(["Download"], await VersionActionsAsync(v2, "reviewer"));
    }

    [Fact]
    public async Task Draft_of_another_author_is_editable_only_by_its_creator()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web], user: "author");
        var playbookId = playbook.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);

        var v2 = (await Api.CreateDraftAsync(playbookId, "author2")).GetProperty("id").GetGuid();

        Assert.Equal(["Edit", "Validate", "Delete", "Download"], await VersionActionsAsync(v2, "author2"));
        Assert.Equal(["Download"], await VersionActionsAsync(v2, "author")); // the playbook owner is not the version author
        Assert.Equal(["Update"], await PlaybookActionsAsync(playbookId, "author"));
        Assert.Empty(await PlaybookActionsAsync(playbookId, "author2"));
    }

    [Fact]
    public async Task Version_author_without_the_author_role_cannot_edit_but_may_delete()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        var v2 = (await Api.CreateDraftAsync(playbook.GetProperty("id").GetGuid())).GetProperty("id").GetGuid();

        using var client = Api.As("author");
        client.DefaultRequestHeaders.Add("X-Test-Roles", "Reviewer"); // the author lost the Author role in Keycloak
        var version = await PlaybookApi.ReadAsync(await client.GetAsync($"/api/v1/versions/{v2}", TestContext.Current.CancellationToken));

        Assert.Equal(["Delete", "Download"], Actions(version));
    }

    [Fact]
    public async Task Archived_playbook_offers_nothing_but_download()
    {
        var playbook = await Api.CreatePlaybookAsync([host.Web]);
        var playbookId = playbook.GetProperty("id").GetGuid();
        await Api.SubmitWithOneTaskAsync(VersionIdOf(playbook), [host.Web]);
        await Api.ReviewViaSqlAsync(VersionIdOf(playbook));
        var v2 = (await Api.CreateDraftAsync(playbookId)).GetProperty("id").GetGuid();
        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        foreach (var user in new[] { "author", "author2", "admin", "reviewer" })
        {
            Assert.Empty(await PlaybookActionsAsync(playbookId, user));
            Assert.Equal(["Download"], await VersionActionsAsync(v2, user)); // the Draft left behind stays read-only
            Assert.Equal(["Download"], await VersionActionsAsync(VersionIdOf(playbook), user));
        }

        // The Approved v1 stays the latest approved version.
        var details = await Api.GetPlaybookAsync(playbookId);
        Assert.Equal(VersionIdOf(playbook), details.GetProperty("latestApprovedVersion").GetProperty("versionId").GetGuid());
    }
}
