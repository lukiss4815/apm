using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// The whole <c>allowedActions</c> table (api.md §5, workflow.md §4): every resource × state × user. For each row the list is
/// compared exactly, every action that is <b>not</b> listed is executed and must fail with the given code without changing
/// anything, and every listed action is executed on a fresh resource and must succeed.
/// <para>
/// The expected values are written out, not computed from the permission classes. <c>+</c> = listed, otherwise the error code
/// of the attempt. User <c>author-</c> = the author after losing every application role in Keycloak.
/// </para>
/// </summary>
public sealed class AllowedActionsMatrixTests(ValidationHostFixture host) : IClassFixture<ValidationHostFixture>, IDisposable
{
    private const string Forbidden = "forbidden";
    private const string SelfReview = "self_review_forbidden";
    private const string Archived = "playbook_archived";
    private const string NotDraft = "version_not_draft";
    private const string NotInReview = "version_not_in_review";
    private const string FirstVersion = "first_version_not_deletable";
    private const string NotValidated = "validation_required";
    private const string GroupArchived = "host_group_archived";
    private const string Invalid = "validation_failed";
    private const string InReviewNow = "playbook_has_version_in_review";
    private const string DraftExists = "draft_already_exists";

    private static readonly Dictionary<string, HttpStatusCode> StatusOfCode = new()
    {
        [Forbidden] = HttpStatusCode.Forbidden,
        [SelfReview] = HttpStatusCode.Forbidden,
        [Invalid] = HttpStatusCode.BadRequest,
    };

    private static readonly string[] VersionActions = ["Edit", "Validate", "Submit", "Delete", "Review", "Download"];

    private PlaybookApi Api => host.Api;

    public void Dispose() => host.Tooling.ResetValidate();

    // ---- versions -------------------------------------------------------------------------------------------------

    /// <summary>state, creator, user, then Edit, Validate, Submit, Delete, Review (Download is always listed).</summary>
    public static TheoryData<string, string, string, string, string, string, string, string> Versions
    {
        get
        {
            var rows = new TheoryData<string, string, string, string, string, string, string, string>();

            void Add(string state, string creator, string user, string edit, string validate, string submit, string delete, string review)
                => rows.Add(state, creator, user, edit, validate, submit, delete, review);

            // Drafts: only the creator works on them; an Admin may discard v > 1; nobody reviews.
            foreach (var (state, submit, delete) in new[]
                     {
                         ("DraftV1Empty", Invalid, FirstVersion),
                         ("DraftV1", NotValidated, FirstVersion),
                         ("DraftV1Passed", "+", FirstVersion),
                         ("DraftV2", NotValidated, "+"),
                         ("DraftV2Outdated", NotValidated, "+"),
                         ("DraftV2Failed", NotValidated, "+"),
                         ("DraftV2Passed", "+", "+"),
                         ("DraftV2PassedGroupArchived", GroupArchived, "+"),
                     })
            {
                Add(state, "author", "author", "+", "+", submit, delete, Forbidden);
                Add(state, "author", "author-", Forbidden, Forbidden, Forbidden, delete, Forbidden);
                Add(state, "author", "author2", Forbidden, Forbidden, Forbidden, Forbidden, Forbidden);
                Add(state, "author", "reviewer", Forbidden, Forbidden, Forbidden, Forbidden, NotInReview);
                Add(state, "author", "lead", Forbidden, Forbidden, Forbidden, Forbidden, NotInReview);
                Add(state, "author", "admin", Forbidden, Forbidden, Forbidden, delete, NotInReview);
            }

            // InReview, Approved, Rejected: immutable; a Reviewer who is not the creator decides an InReview version once.
            foreach (var (state, review) in new[] { ("InReview", "+"), ("Approved", NotInReview), ("Rejected", NotInReview) })
            {
                Add(state, "author", "author", NotDraft, NotDraft, NotDraft, NotDraft, Forbidden);
                Add(state, "author", "author-", Forbidden, Forbidden, Forbidden, NotDraft, Forbidden);
                Add(state, "author", "author2", Forbidden, Forbidden, Forbidden, Forbidden, Forbidden);
                Add(state, "author", "reviewer", Forbidden, Forbidden, Forbidden, Forbidden, review);
                Add(state, "author", "lead", Forbidden, Forbidden, Forbidden, Forbidden, review);
                Add(state, "author", "admin", Forbidden, Forbidden, Forbidden, NotDraft, review);
            }

            // Separation of duties: the creator never reviews, with the Reviewer role and also as Admin.
            Add("InReview", "lead", "lead", NotDraft, NotDraft, NotDraft, NotDraft, SelfReview);
            Add("InReview", "lead", "reviewer", Forbidden, Forbidden, Forbidden, Forbidden, "+");
            Add("InReview", "lead", "admin", Forbidden, Forbidden, Forbidden, NotDraft, "+");
            Add("InReview", "admin", "admin", NotDraft, NotDraft, NotDraft, NotDraft, SelfReview);
            Add("InReview", "admin", "lead", Forbidden, Forbidden, Forbidden, Forbidden, "+");
            Add("DraftV2Passed", "lead", "lead", "+", "+", "+", "+", SelfReview);

            // Archived playbook: everything is read-only (also the Passed Draft left behind).
            foreach (var state in new[] { "ArchivedDraftV2Passed", "ArchivedApproved" })
            {
                Add(state, "author", "author", Archived, Archived, Archived, Archived, Forbidden);
                Add(state, "author", "author-", Forbidden, Forbidden, Forbidden, Archived, Forbidden);
                Add(state, "author", "author2", Forbidden, Forbidden, Forbidden, Forbidden, Forbidden);
                Add(state, "author", "reviewer", Forbidden, Forbidden, Forbidden, Forbidden, Archived);
                Add(state, "author", "lead", Forbidden, Forbidden, Forbidden, Forbidden, Archived);
                Add(state, "author", "admin", Forbidden, Forbidden, Forbidden, Archived, Archived);
            }

            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Version(string state, string creator, string user, string edit, string validate, string submit, string delete, string review)
    {
        var expected = VersionActions.Zip([edit, validate, submit, delete, review, "+"]).ToList();
        var versionId = await BuildVersionAsync(state, creator);

        Assert.Equal(expected.Where(e => e.Second == "+").Select(e => e.First), await ListedAsync($"/api/v1/versions/{versionId}", user));

        var before = await SnapshotAsync(versionId);
        foreach (var (action, code) in expected.Where(e => e.Second != "+"))
        {
            using var response = await RunVersionActionAsync(action, versionId, user);
            await AssertCodeAsync(response, code, $"{state} by {creator}: {action} as {user}");
        }

        Assert.Equal(before, await SnapshotAsync(versionId));

        foreach (var (action, _) in expected.Where(e => e.Second == "+"))
        {
            using var response = await RunVersionActionAsync(action, await BuildVersionAsync(state, creator), user);
            await AssertSuccessAsync(response, $"{state} by {creator}: {action} as {user}");
        }
    }

    private async Task<Guid> BuildVersionAsync(string state, string creator)
    {
        if (state.StartsWith("Archived", StringComparison.Ordinal))
        {
            var archived = await BuildVersionAsync(state["Archived".Length..], creator);
            var playbookId = (await Api.GetVersionAsync(archived)).GetProperty("playbookId").GetGuid();
            using var response = await Api.SendAsync(creator, HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}");
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return archived;
        }

        // A group of its own when the state archives it, otherwise the shared one.
        var group = state == "DraftV2PassedGroupArchived" ? await Api.CreateGroupAsync() : host.Web;
        switch (state)
        {
            case "DraftV1Empty":
                return PlaybookApi.VersionIdOf(await Api.CreatePlaybookAsync([group], creator));
            case "DraftV1":
                return (await Api.CreateGoldenDraftAsync([group], creator)).VersionId;
            case "DraftV1Passed":
                return await PassedAsync((await Api.CreateGoldenDraftAsync([group], creator)).VersionId);
            case "InReview":
                return (await Api.CreateInReviewAsync([group], creator)).VersionId;
            case "Approved" or "Rejected":
                var decided = (await Api.CreateInReviewAsync([group], creator)).VersionId;
                await Api.ReviewOkAsync(decided, "reviewer", state, "Decided.");
                return decided;
        }

        // Draft v2 on top of an approved v1.
        var (id, v1) = await Api.CreateInReviewAsync([group], creator);
        await Api.ReviewOkAsync(v1);
        var v2 = (await Api.CreateDraftAsync(id, creator)).GetProperty("id").GetGuid();
        switch (state)
        {
            case "DraftV2":
                return v2;
            case "DraftV2Passed":
                return await PassedAsync(v2);
            case "DraftV2PassedGroupArchived":
                await PassedAsync(v2);
                await Api.ArchiveGroupAsync(group);
                return v2;
            case "DraftV2Outdated":
                await PassedAsync(v2);
                var rowVersion = PlaybookApi.RowVersionOf(await Api.GetVersionAsync(v2));
                await Api.SaveOkAsync(v2, ValidationApi.GoldenBody(rowVersion, [group], ValidationApi.GoldenTasks("latest")), creator);
                Assert.Equal("Outdated", ValidationApi.StatusOf(await Api.GetVersionAsync(v2)));
                return v2;
            case "DraftV2Failed":
                host.Tooling.ValidateResponder = _ => StubToolingHandler.LintFailing(StubToolingHandler.Issue(2, "risky-shell-pipe", "x"));
                await Api.ValidateOkAsync(v2, creator);
                host.Tooling.ResetValidate();
                Assert.Equal("Failed", ValidationApi.StatusOf(await Api.GetVersionAsync(v2)));
                return v2;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown state.");
        }

        async Task<Guid> PassedAsync(Guid versionId)
        {
            await Api.ValidateOkAsync(versionId, creator);
            Assert.Equal("Passed", ValidationApi.StatusOf(await Api.GetVersionAsync(versionId)));
            return versionId;
        }
    }

    private async Task<HttpResponseMessage> RunVersionActionAsync(string action, Guid versionId, string user)
    {
        var url = $"/api/v1/versions/{versionId}";
        switch (action)
        {
            case "Edit":
                var version = await Api.GetVersionAsync(versionId);
                var groups = version.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ToList();
                return await SendAsAsync(user, HttpMethod.Put, url, ValidationApi.GoldenBody(PlaybookApi.RowVersionOf(version), groups, ValidationApi.GoldenTasks()));
            case "Validate":
                return await SendAsAsync(user, HttpMethod.Post, $"{url}/validations");
            case "Submit":
                return await SendAsAsync(user, HttpMethod.Post, $"{url}/submit");
            case "Delete":
                return await SendAsAsync(user, HttpMethod.Delete, url);
            case "Review":
                return await SendAsAsync(user, HttpMethod.Post, $"{url}/reviews", new { decision = "Approved" });
            case "Download":
                return await SendAsAsync(user, HttpMethod.Get, $"{url}/yaml");
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action.");
        }
    }

    private async Task<string> SnapshotAsync(Guid versionId)
    {
        var version = await Api.GetVersionAsync(versionId);
        var playbook = await Api.GetPlaybookAsync(version.GetProperty("playbookId").GetGuid());
        return $"{version.GetRawText()}\n{playbook.GetRawText()}\nruns={await Api.RunCountAsync(versionId)}\n{await EventCountAsync()}";
    }

    // ---- playbooks ------------------------------------------------------------------------------------------------

    /// <summary>state, user, then Update, Archive, CreateDraft; the owner is <c>author</c>.</summary>
    public static TheoryData<string, string, string, string, string> Playbooks => new()
    {
        { "Draft", "author", "+", "+", DraftExists },
        { "Draft", "author-", "+", "+", Forbidden }, // the owner manages the playbook also without the Author role
        { "Draft", "admin", "+", "+", DraftExists },
        { "Draft", "author2", Forbidden, Forbidden, DraftExists },
        { "Draft", "lead", Forbidden, Forbidden, DraftExists },
        { "Draft", "reviewer", Forbidden, Forbidden, Forbidden },

        { "InReview", "author", "+", InReviewNow, "+" },
        { "InReview", "author-", "+", InReviewNow, Forbidden },
        { "InReview", "admin", "+", InReviewNow, "+" },
        { "InReview", "author2", Forbidden, Forbidden, "+" },
        { "InReview", "lead", Forbidden, Forbidden, "+" },
        { "InReview", "reviewer", Forbidden, Forbidden, Forbidden },

        { "InReviewAndDraft", "author", "+", InReviewNow, DraftExists },
        { "InReviewAndDraft", "admin", "+", InReviewNow, DraftExists },
        { "InReviewAndDraft", "author2", Forbidden, Forbidden, DraftExists },
        { "InReviewAndDraft", "lead", Forbidden, Forbidden, DraftExists },
        { "InReviewAndDraft", "reviewer", Forbidden, Forbidden, Forbidden },

        { "Approved", "author", "+", "+", "+" },
        { "Approved", "admin", "+", "+", "+" },
        { "Approved", "author2", Forbidden, Forbidden, "+" },
        { "Approved", "lead", Forbidden, Forbidden, "+" },
        { "Approved", "reviewer", Forbidden, Forbidden, Forbidden },

        { "Rejected", "author", "+", "+", "+" },
        { "Rejected", "admin", "+", "+", "+" },
        { "Rejected", "author2", Forbidden, Forbidden, "+" },
        { "Rejected", "lead", Forbidden, Forbidden, "+" },
        { "Rejected", "reviewer", Forbidden, Forbidden, Forbidden },

        { "ArchivedApproved", "author", Archived, Archived, Archived },
        { "ArchivedApproved", "author-", Archived, Archived, Forbidden },
        { "ArchivedApproved", "admin", Archived, Archived, Archived },
        { "ArchivedApproved", "author2", Forbidden, Forbidden, Archived },
        { "ArchivedApproved", "lead", Forbidden, Forbidden, Archived },
        { "ArchivedApproved", "reviewer", Forbidden, Forbidden, Forbidden },
    };

    [Theory]
    [MemberData(nameof(Playbooks))]
    public async Task Playbook(string state, string user, string update, string archive, string createDraft)
    {
        var expected = new[] { ("Update", update), ("Archive", archive), ("CreateDraft", createDraft) };
        var playbookId = await BuildPlaybookAsync(state);

        Assert.Equal(expected.Where(e => e.Item2 == "+").Select(e => e.Item1), await ListedAsync($"/api/v1/playbooks/{playbookId}", user));

        var before = await PlaybookSnapshotAsync(playbookId);
        foreach (var (action, code) in expected.Where(e => e.Item2 != "+"))
        {
            using var response = await RunPlaybookActionAsync(action, playbookId, user);
            await AssertCodeAsync(response, code, $"{state}: {action} as {user}");
        }

        Assert.Equal(before, await PlaybookSnapshotAsync(playbookId));

        foreach (var (action, _) in expected.Where(e => e.Item2 == "+"))
        {
            using var response = await RunPlaybookActionAsync(action, await BuildPlaybookAsync(state), user);
            await AssertSuccessAsync(response, $"{state}: {action} as {user}");
        }
    }

    private async Task<Guid> BuildPlaybookAsync(string state)
    {
        var versionId = await BuildVersionAsync(
            state switch { "Draft" => "DraftV1", "InReviewAndDraft" => "InReview", _ => state },
            "author");
        var playbookId = (await Api.GetVersionAsync(versionId)).GetProperty("playbookId").GetGuid();
        if (state == "InReviewAndDraft")
        {
            await Api.CreateDraftAsync(playbookId);
        }

        return playbookId;
    }

    private Task<HttpResponseMessage> RunPlaybookActionAsync(string action, Guid playbookId, string user) => action switch
    {
        "Update" => SendAsAsync(user, HttpMethod.Put, $"/api/v1/playbooks/{playbookId}", new { name = PlaybookApi.NewName("Renamed") }),
        "Archive" => SendAsAsync(user, HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"),
        _ => SendAsAsync(user, HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions"),
    };

    private async Task<string> PlaybookSnapshotAsync(Guid playbookId)
        => $"{(await Api.GetPlaybookAsync(playbookId)).GetRawText()}\n{(await Api.GetAsync($"/api/v1/playbooks/{playbookId}/versions")).GetRawText()}\n{await EventCountAsync()}";

    // ---- host groups ----------------------------------------------------------------------------------------------

    /// <summary>archived, user, then Update and Archive (always the same rule).</summary>
    public static TheoryData<bool, string, string> HostGroups => new()
    {
        { false, "admin", "+" },
        { false, "author", Forbidden },
        { false, "author2", Forbidden },
        { false, "reviewer", Forbidden },
        { false, "lead", Forbidden },
        { true, "admin", GroupArchived },
        { true, "author", Forbidden },
        { true, "author2", Forbidden },
        { true, "reviewer", Forbidden },
        { true, "lead", Forbidden },
    };

    [Theory]
    [MemberData(nameof(HostGroups))]
    public async Task HostGroup(bool archived, string user, string outcome)
    {
        var groupId = await BuildGroupAsync(archived);
        Assert.Equal(outcome == "+" ? ["Update", "Archive"] : [], await ListedGroupAsync(groupId, user));

        var before = await GroupSnapshotAsync(groupId);
        foreach (var action in new[] { "Update", "Archive" })
        {
            var id = outcome == "+" ? await BuildGroupAsync(archived) : groupId;
            using var response = action == "Update"
                ? await SendAsAsync(user, HttpMethod.Put, $"/api/v1/host-groups/{id}", new { description = "Changed" })
                : await SendAsAsync(user, HttpMethod.Delete, $"/api/v1/host-groups/{id}");
            if (outcome == "+")
            {
                await AssertSuccessAsync(response, $"{action} as {user}");
            }
            else
            {
                await AssertCodeAsync(response, outcome, $"{action} as {user}");
            }
        }

        if (outcome != "+")
        {
            Assert.Equal(before, await GroupSnapshotAsync(groupId));
        }
    }

    private async Task<Guid> BuildGroupAsync(bool archived)
    {
        var id = await Api.CreateGroupAsync();
        if (archived)
        {
            await Api.ArchiveGroupAsync(id);
        }

        return id;
    }

    private async Task<JsonElement> GroupAsync(Guid id, string user)
        => (await Api.GetAsync("/api/v1/host-groups?includeArchived=true", user)).EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == id);

    private async Task<string[]> ListedGroupAsync(Guid id, string user) => PlaybookApi.Actions(await GroupAsync(id, user));

    private async Task<string> GroupSnapshotAsync(Guid id) => $"{(await GroupAsync(id, "admin")).GetRawText()}\n{await EventCountAsync()}";

    // ---- helpers --------------------------------------------------------------------------------------------------

    private Task<long> EventCountAsync() => Api.CountAsync("SELECT count(*) FROM audit_events");

    private async Task<string[]> ListedAsync(string url, string user)
    {
        using var response = await SendAsAsync(user, HttpMethod.Get, url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return PlaybookApi.Actions(await PlaybookApi.ReadAsync(response));
    }

    /// <summary><c>name-</c> = that user with no application role in the token.</summary>
    private async Task<HttpResponseMessage> SendAsAsync(string user, HttpMethod method, string url, object? body = null)
    {
        using var client = Api.As(user.TrimEnd('-'));
        if (user.EndsWith('-'))
        {
            client.DefaultRequestHeaders.Add("X-Test-Roles", "offline_access");
        }

        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, string code, string what)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(!response.IsSuccessStatusCode && text.Contains($"\"code\":\"{code}\"", StringComparison.Ordinal), $"{what}: expected {code}, got {(int)response.StatusCode} {text}");
        await Problem.AssertAsync(response, (int)StatusOfCode.GetValueOrDefault(code, HttpStatusCode.Conflict), code);
    }

    private static async Task AssertSuccessAsync(HttpResponseMessage response, string what)
        => Assert.True(response.IsSuccessStatusCode, $"{what} is listed but failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
}
