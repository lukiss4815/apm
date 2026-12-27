using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;
using static Apm.Api.IntegrationTests.Infrastructure.ReviewApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// The acceptance scenario of workflow.md §8 as one test with the five test users, only through the API (B5 criterion 1).
/// The comments carry the step numbers. The tooling is the stub: it reports <c>no-changed-when</c> for a command task
/// without <c>changed_when</c>, like the real ansible-lint.
/// </summary>
public sealed class EndToEndScenarioTests(ValidationHostFixture host) : IClassFixture<ValidationHostFixture>
{
    private PlaybookApi Api => host.Api;

    [Fact]
    public async Task Workflow_section_8()
    {
        host.Tooling.ValidateResponder = yaml => yaml.Contains("changed_when: false", StringComparison.Ordinal)
            ? StubToolingHandler.Passing()
            : StubToolingHandler.LintFailing(StubToolingHandler.Issue(
                ValidationApi.LineOf(yaml, "ansible.builtin.command:"), "no-changed-when", "Commands should not change things if nothing needs doing."));

        // 1. author creates "Install nginx" for web → v1 Draft; author2 cannot save it.
        var playbook = await Api.CreatePlaybookAsync([host.Web], "author", "Install nginx");
        var playbookId = playbook.GetProperty("id").GetGuid();
        var v1 = VersionIdOf(playbook);
        Assert.Equal("Draft", await StatusAsync(v1));
        Assert.Equal(["Update", "Archive"], Actions(await Api.GetPlaybookAsync(playbookId)));
        Assert.Equal(["Edit", "Validate", "Download"], await ActionsAsync(v1, "author"));
        using (var foreign = await SaveAsync(v1, "author2", changedWhen: false))
        {
            await Problem.AssertAsync(foreign, 403, "forbidden");
        }

        // 2. Three tasks, validate → no-changed-when on the command task → changedWhen: false → Passed → submit.
        await SaveOkAsync(v1, "author", changedWhen: null);
        var failed = await ValidateAsync(v1, "author");
        Assert.Equal("Failed", failed.GetProperty("state").GetProperty("status").GetString());
        var issue = Assert.Single(failed.GetProperty("runs")[1].GetProperty("issues").EnumerateArray().ToList());
        Assert.Equal("no-changed-when", issue.GetProperty("rule").GetString());
        Assert.Equal(3, issue.GetProperty("taskPosition").GetInt32());
        await ExpectAsync(Api.SubmitAsync(v1), 409, "validation_required");

        await SaveOkAsync(v1, "author", changedWhen: false);
        Assert.Equal("Passed", (await ValidateAsync(v1, "author")).GetProperty("state").GetProperty("status").GetString());
        Assert.Equal(["Edit", "Validate", "Submit", "Download"], await ActionsAsync(v1, "author"));
        await SubmitAsync(v1, "author");
        Assert.Equal(["Download"], await ActionsAsync(v1, "author"));

        // 3. author has no Reviewer role: the policy answers, not the self-review rule.
        await ExpectAsync(Api.ReviewAsync(v1, "author"), 403, "forbidden");
        Assert.Equal("InReview", await StatusAsync(v1));

        // 4. reviewer sees v1 in the queue and rejects it; without a comment it is 400.
        Assert.Equal([v1], await PendingAsync("reviewer"));
        Assert.Equal(["Review", "Download"], await ActionsAsync(v1, "reviewer"));
        await ExpectAsync(Api.ReviewAsync(v1, "reviewer", "Rejected"), 400, "validation_failed");
        await ReviewAsync(v1, "reviewer", "Rejected", "Please use the latest package.");
        Assert.Equal("Rejected", await StatusAsync(v1));
        Assert.Empty(await PendingAsync("reviewer"));
        await ExpectAsync(Api.ReviewAsync(v1, "lead"), 409, "version_not_in_review");

        // 5. author creates v2 from v1 and sees the comment; lead cannot start another Draft; author fixes, validates, submits.
        Assert.Equal("Please use the latest package.", (await Api.GetVersionAsync(v1)).GetProperty("review").GetProperty("comment").GetString());
        var draft2 = await CreateDraftAsync(playbookId, "author");
        var v2 = draft2.GetProperty("id").GetGuid();
        Assert.Equal(2, draft2.GetProperty("versionNumber").GetInt32());
        Assert.Equal(v1, draft2.GetProperty("parentVersionId").GetGuid());
        Assert.Equal(3, draft2.GetProperty("tasks").GetArrayLength());
        await ExpectAsync(Api.SendAsync("lead", HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions"), 409, "draft_already_exists");
        await SaveOkAsync(v2, "author", changedWhen: false, aptState: "latest");
        await ValidateAsync(v2, "author");
        await SubmitAsync(v2, "author");

        // 6. lead approves v2 → latest approved version, downloadable with the hash of its bytes.
        Assert.Equal([v2], await PendingAsync("lead"));
        await ReviewAsync(v2, "lead", "Approved");
        Assert.Equal(v2, LatestApproved(await Api.GetPlaybookAsync(playbookId)));
        var approvedYaml = await DownloadAsync(v2, "author2");
        Assert.Contains("state: !unsafe \"latest\"", approvedYaml, StringComparison.Ordinal);

        // 7. lead creates, validates and submits v3 and cannot review it; v2 stays the approved one; no archive meanwhile.
        var v3 = (await CreateDraftAsync(playbookId, "lead")).GetProperty("id").GetGuid();
        await ExpectAsync(Api.SubmitAsync(v3, "lead"), 409, "validation_required"); // a copy has no runs
        await ValidateAsync(v3, "lead");
        await SubmitAsync(v3, "lead");
        await ExpectAsync(Api.ReviewAsync(v3, "lead"), 403, "self_review_forbidden");
        Assert.Empty(await PendingAsync("lead"));
        Assert.Equal([v3], await PendingAsync("reviewer"));
        Assert.Equal(["Download"], await ActionsAsync(v3, "lead"));
        Assert.Equal(v2, LatestApproved(await Api.GetPlaybookAsync(playbookId)));
        Assert.Equal(approvedYaml, await DownloadAsync(v2, "author"));
        Assert.Equal(["Update", "CreateDraft"], Actions(await Api.GetPlaybookAsync(playbookId))); // no Archive
        await ExpectAsync(Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"), 409, "playbook_has_version_in_review");

        // 8. An Admin does not bypass separation of duties.
        var own = await Api.CreatePlaybookAsync([host.Web], "admin", "Admin playbook");
        var adminVersion = VersionIdOf(own);
        host.Clock.Tick();
        await SaveOkAsync(adminVersion, "admin", changedWhen: false);
        await ValidateAsync(adminVersion, "admin");
        await SubmitAsync(adminVersion, "admin");
        await ExpectAsync(Api.ReviewAsync(adminVersion, "admin"), 403, "self_review_forbidden");
        await ExpectAsync(Api.ReviewAsync(adminVersion, "admin", "Rejected", "No."), 403, "self_review_forbidden");
        Assert.Equal([v3], await PendingAsync("admin"));
        Assert.Equal([v3, adminVersion], await PendingAsync("reviewer")); // oldest first
        Assert.Equal("InReview", await StatusAsync(adminVersion));

        // 9. The audit log of the playbook tells the whole story to every user; the full log only to an Admin.
        var story = Items(await Api.AuditAsync($"?playbookId={playbookId}&pageSize=100", "author2"))
            .Reverse()
            .Select(e => (e.GetProperty("actor").GetProperty("displayName").GetString(), e.GetProperty("action").GetString(), e.GetProperty("versionId").ValueKind == JsonValueKind.Null ? (Guid?)null : e.GetProperty("versionId").GetGuid()))
            .ToList();
        const string author = "Anna Author";
        const string lead = "Lee Lead";
        Assert.Equal([(author, "playbook.created", null), (author, "version.draft_created", v1)], story.Take(2).OrderBy(s => s.Item2, StringComparer.Ordinal)); // one instant
        Assert.Equal(
            [
                (author, "version.draft_saved", v1),
                (author, "version.validated", v1),
                (author, "version.draft_saved", v1),
                (author, "version.validated", v1),
                (author, "version.submitted", v1),
                ("Rita Reviewer", "version.rejected", v1),
                (author, "version.draft_created", v2),
                (author, "version.draft_saved", v2),
                (author, "version.validated", v2),
                (author, "version.submitted", v2),
                (lead, "version.approved", v2),
                ("Bob Author", "version.downloaded", v2),
                (lead, "version.draft_created", v3),
                (lead, "version.validated", v3),
                (lead, "version.submitted", v3),
                (author, "version.downloaded", v2),
            ],
            story.Skip(2));
        await ExpectAsync(Api.SendAsync("author2", HttpMethod.Get, "/api/v1/audit-events"), 403, "forbidden");

        var full = await Api.AuditAsync("?pageSize=100");
        Assert.Equal(await Api.CountAsync("SELECT count(*) FROM audit_events"), full.GetProperty("totalCount").GetInt64());
        Assert.Contains(Items(full), e => e.GetProperty("action").GetString() == "module.imported");
    }

    // Every changing step ends with a tick of the clock, so the order of the audit log is the order of the steps.

    private static object[] Tasks(bool? changedWhen, string aptState) =>
    [
        new { position = 1, name = "Install nginx package", moduleFqcn = Apt, @params = new { name = new[] { "nginx" }, state = aptState } },
        new { position = 2, name = "Upload configuration", moduleFqcn = "ansible.builtin.copy", @params = new { content = "server {}\n", dest = "/etc/nginx/conf.d/app.conf", mode = "0644" } },
        new { position = 3, name = "Check configuration", moduleFqcn = Command, @params = new { cmd = "nginx -t" }, changedWhen },
    ];

    private async Task<HttpResponseMessage> SaveAsync(Guid versionId, string user, bool? changedWhen, string aptState = "present")
    {
        var rowVersion = RowVersionOf(await Api.GetVersionAsync(versionId));
        return await Api.SaveAsync(versionId, ValidationApi.GoldenBody(rowVersion, [host.Web], Tasks(changedWhen, aptState)), user);
    }

    private async Task SaveOkAsync(Guid versionId, string user, bool? changedWhen, string aptState = "present")
    {
        host.Clock.Tick();
        using var response = await SaveAsync(versionId, user, changedWhen, aptState);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        host.Clock.Tick();
    }

    private Task<JsonElement> ValidateAsync(Guid versionId, string user) => StepAsync(Api.ValidateOkAsync(versionId, user));

    private Task<JsonElement> SubmitAsync(Guid versionId, string user) => StepAsync(Api.SubmitOkAsync(versionId, user));

    private Task<JsonElement> ReviewAsync(Guid versionId, string user, string decision, string? comment = null)
        => StepAsync(Api.ReviewOkAsync(versionId, user, decision, comment));

    private Task<JsonElement> CreateDraftAsync(Guid playbookId, string user) => StepAsync(Api.CreateDraftAsync(playbookId, user));

    private async Task<T> StepAsync<T>(Task<T> step)
    {
        var result = await step;
        host.Clock.Tick();
        return result;
    }

    private async Task<string> DownloadAsync(Guid versionId, string user)
    {
        using var response = await Api.SendAsync(user, HttpMethod.Get, $"/api/v1/versions/{versionId}/yaml");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("attachment; filename=\"install-nginx-v2.yml\"", response.Content.Headers.GetValues("Content-Disposition").Single());
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), response.Headers.GetValues("X-Content-Sha256").Single());
        host.Clock.Tick();
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    private static async Task ExpectAsync(Task<HttpResponseMessage> request, int status, string code)
    {
        using var response = await request;
        await Problem.AssertAsync(response, status, code);
    }

    private async Task<string?> StatusAsync(Guid versionId) => (await Api.GetVersionAsync(versionId)).GetProperty("status").GetString();

    private async Task<string[]> ActionsAsync(Guid versionId, string user) => Actions(await Api.GetVersionAsync(versionId, user));

    private async Task<Guid[]> PendingAsync(string user) => (await Api.PendingAsync(user)).Select(p => p.GetProperty("versionId").GetGuid()).ToArray();

    private static Guid LatestApproved(JsonElement playbook) => playbook.GetProperty("latestApprovedVersion").GetProperty("versionId").GetGuid();
}
