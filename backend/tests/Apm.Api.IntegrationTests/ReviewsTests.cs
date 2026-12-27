using System.Net;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;
using static Apm.Api.IntegrationTests.Infrastructure.ReviewApi;

namespace Apm.Api.IntegrationTests;

/// <summary><c>createReview</c>: result, order of checks and comment rules (api.md §3, §4; workflow.md §2, §4).</summary>
public sealed class ReviewsTests(ValidationHostFixture host) : IClassFixture<ValidationHostFixture>
{
    private PlaybookApi Api => host.Api;

    private Task<long> ReviewCountAsync(Guid versionId) => Api.CountAsync("SELECT count(*) FROM reviews WHERE version_id = @id", ("id", versionId));

    private Task<string> StatusAsync(Guid versionId)
        => Db.ScalarAsync<string>(Api.ConnectionString, "SELECT status FROM playbook_versions WHERE id = @id", ("id", versionId));

    private Task<long> DecisionEventsAsync(Guid versionId)
        => Api.CountAsync("SELECT count(*) FROM audit_events WHERE version_id = @id AND action IN ('version.approved', 'version.rejected')", ("id", versionId));

    /// <summary>A version of <paramref name="author"/> in the given state.</summary>
    private async Task<Guid> VersionAsync(string state, string author)
    {
        if (state == "Draft")
        {
            return (await Api.CreateGoldenDraftAsync([host.Web], author)).VersionId;
        }

        var (_, versionId) = await Api.CreateInReviewAsync([host.Web], author);
        if (state != "InReview")
        {
            await Api.ReviewOkAsync(versionId, "reviewer", state, state == "Rejected" ? "No." : null);
        }

        return versionId;
    }

    // ---- result ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Approved", null, "version.approved")]
    [InlineData("Approved", "Looks good", "version.approved")]
    [InlineData("Rejected", "Please add a handler", "version.rejected")]
    public async Task Review_is_201_with_the_version_as_location_sets_the_status_and_writes_one_event(string decision, string? comment, string action)
    {
        var (playbookId, versionId) = await Api.CreateInReviewAsync([host.Web]);
        var before = await Api.GetVersionAsync(versionId);
        host.Clock.Tick();

        using var response = await Api.ReviewAsync(versionId, "reviewer", decision, comment);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/v1/versions/{versionId}", response.Headers.Location?.OriginalString);
        var review = await ReadAsync(response);
        Assert.Equal(["id", "versionId", "reviewer", "decision", "comment", "createdAt"], PropertyNames(review));
        Assert.Equal(versionId, review.GetProperty("versionId").GetGuid());
        Assert.Equal("Rita Reviewer", review.GetProperty("reviewer").GetProperty("displayName").GetString());
        Assert.Equal(decision, review.GetProperty("decision").GetString());
        Assert.Equal(comment, review.GetProperty("comment").GetString());
        Assert.Equal(host.Clock.GetUtcNow(), review.GetProperty("createdAt").GetDateTimeOffset());

        var version = await Api.GetVersionAsync(versionId);
        Assert.Equal(decision, version.GetProperty("status").GetString());
        Assert.True(JsonElement.DeepEquals(review, version.GetProperty("review")));
        Assert.Equal(before.GetProperty("updatedAt").GetRawText(), version.GetProperty("updatedAt").GetRawText()); // the version stays immutable

        // playbooks.updated_at = last activity (database.md §6).
        Assert.Equal(host.Clock.GetUtcNow(), (await Api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetDateTimeOffset());

        var events = Items(await Api.AuditAsync($"?versionId={versionId}")).Where(e => e.GetProperty("occurredAt").GetDateTimeOffset() == host.Clock.GetUtcNow()).ToList();
        var decided = Assert.Single(events);
        Assert.Equal(action, decided.GetProperty("action").GetString());
        Assert.Equal("version", decided.GetProperty("entityType").GetString());
        Assert.Equal(versionId.ToString(), decided.GetProperty("entityId").GetString());
        Assert.Equal(playbookId, decided.GetProperty("playbookId").GetGuid());
        Assert.Equal("Rita Reviewer", decided.GetProperty("actor").GetProperty("displayName").GetString());
        Assert.Equal($$"""{"reviewId":"{{review.GetProperty("id").GetGuid()}}"}""", JsonSerializer.Serialize(decided.GetProperty("details")));
    }

    [Fact]
    public async Task Response_has_the_precision_the_database_stores()
    {
        var (_, versionId) = await Api.CreateInReviewAsync([host.Web]);
        host.Clock.Advance(TimeSpan.FromTicks(7)); // 0.7 µs
        JsonElement review;
        try
        {
            review = await Api.ReviewOkAsync(versionId);
        }
        finally
        {
            // Back to whole microseconds: the other tests of the class compare this clock with stored values.
            host.Clock.Advance(TimeSpan.FromTicks(3));
        }

        var stored = (await Api.GetVersionAsync(versionId)).GetProperty("review");
        Assert.Equal(stored.GetProperty("createdAt").GetRawText(), review.GetProperty("createdAt").GetRawText());
    }

    // ---- order of checks ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_a_token_401_and_without_the_reviewer_role_403_before_anything_else()
    {
        using (var anonymous = Api.Factory.CreateClient())
        using (var response = await anonymous.PostAsync($"/api/v1/versions/{Guid.NewGuid()}/reviews", null, TestContext.Current.CancellationToken))
        {
            await Problem.AssertAsync(response, 401, "unauthorized");
        }

        // The author has no Reviewer role: the policy answers before the body, the id and the self-review rule.
        var versionId = await VersionAsync("InReview", "author");
        foreach (var user in new[] { "author", "author2" })
        {
            await Problem.AssertAsync(await Api.ReviewAsync(versionId, user), 403, "forbidden");
        }

        await Problem.AssertAsync(await Api.ReviewRawAsync(Guid.NewGuid(), "author", "{"), 403, "forbidden");

        // Admin alone is not a Reviewer.
        using var client = Api.As("admin");
        client.DefaultRequestHeaders.Add("X-Test-Roles", "Admin,Author");
        using var adminOnly = await client.PostAsync($"/api/v1/versions/{versionId}/reviews", null, TestContext.Current.CancellationToken);
        await Problem.AssertAsync(adminOnly, 403, "forbidden");
        Assert.Equal(0L, await ReviewCountAsync(versionId));
    }

    [Theory]
    [InlineData("{", "")]
    [InlineData("", "")]
    [InlineData("null", "")]
    [InlineData("{}", "decision")]
    [InlineData("""{"comment": "x"}""", "decision")]
    [InlineData("""{"decision": null}""", "decision")]
    [InlineData("""{"decision": 0}""", "decision")]
    [InlineData("""{"decision": ["Approved"]}""", "decision")]
    [InlineData("""{"decision": "Approved", "comment": 1}""", "comment")]
    public async Task Malformed_body_is_400_also_for_an_unknown_version(string body, string key)
    {
        using var response = await Api.ReviewRawAsync(Guid.NewGuid(), "reviewer", body);

        Assert.Equal([key], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
    }

    [Fact]
    public async Task Unknown_version_is_404_also_with_an_invalid_decision_and_other_content_types_are_415()
    {
        await Problem.AssertAsync(await Api.ReviewAsync(Guid.NewGuid(), "reviewer"), 404, "not_found");
        await Problem.AssertAsync(await Api.ReviewAsync(Guid.NewGuid(), "reviewer", "Maybe"), 404, "not_found");
        await Problem.AssertAsync(await Api.ReviewRawAsync(Guid.NewGuid(), "reviewer", "decision=Approved", "text/plain"), 415, "unsupported_media_type");
        using var malformedId = await Api.SendAsync("reviewer", HttpMethod.Post, "/api/v1/versions/42/reviews", new { decision = "Approved" });
        await Problem.AssertAsync(malformedId, 404, "not_found");
    }

    [Theory]
    [InlineData("lead", "Draft")]
    [InlineData("lead", "InReview")]
    [InlineData("lead", "Approved")]
    [InlineData("lead", "Rejected")]
    [InlineData("admin", "Draft")]
    [InlineData("admin", "InReview")]
    [InlineData("admin", "Approved")]
    [InlineData("admin", "Rejected")]
    public async Task Self_review_is_403_in_every_status_also_for_admin(string user, string state)
    {
        var versionId = await VersionAsync(state, user);
        var events = await DecisionEventsAsync(versionId);

        foreach (var (decision, comment) in new[] { ("Approved", null), ("Rejected", "No."), ("Rejected", " "), ("Maybe", (string?)null) })
        {
            await Problem.AssertAsync(await Api.ReviewAsync(versionId, user, decision, comment), 403, "self_review_forbidden");
        }

        Assert.Equal(state, await StatusAsync(versionId));
        Assert.Equal(events, await DecisionEventsAsync(versionId));
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Approved")]
    [InlineData("Rejected")]
    public async Task A_version_that_is_not_in_review_is_409_before_the_content_rules(string state)
    {
        var versionId = await VersionAsync(state, "author");
        var reviews = await ReviewCountAsync(versionId);

        // Valid, blank comment, invalid decision, invalid comment: the state wins over every content rule (step 5 before 6).
        foreach (var (decision, comment) in new[] { ("Approved", null), ("Rejected", " "), ("Rejected", null), ("Maybe", null), ("Approved", "\u0000") })
        {
            await Problem.AssertAsync(await Api.ReviewAsync(versionId, "lead", decision, comment), 409, "version_not_in_review");
        }

        Assert.Equal(state, await StatusAsync(versionId));
        Assert.Equal(reviews, await ReviewCountAsync(versionId));
        Assert.Equal(reviews, await DecisionEventsAsync(versionId));
    }

    [Fact]
    public async Task Archived_playbook_wins_over_the_version_status_but_not_over_self_review()
    {
        var (playbookId, versionId) = await Api.CreateGoldenDraftAsync([host.Web], "lead");
        using (var archive = await Api.SendAsync("lead", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        await Problem.AssertAsync(await Api.ReviewAsync(versionId, "reviewer", "Maybe"), 409, "playbook_archived");
        await Problem.AssertAsync(await Api.ReviewAsync(versionId, "lead"), 403, "self_review_forbidden");
    }

    // ---- content --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Maybe")]
    [InlineData("approved")]
    [InlineData("0")]
    [InlineData("Approved,Rejected")]
    [InlineData(" Approved")]
    [InlineData("InReview")]
    [InlineData("")]
    public async Task Unknown_decision_is_400_on_a_version_in_review(string decision)
    {
        var versionId = await VersionAsync("InReview", "author");

        using var response = await Api.ReviewAsync(versionId, "reviewer", decision);

        Assert.Equal(["decision"], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
        Assert.Equal("InReview", await StatusAsync(versionId));
    }

    [Fact]
    public async Task Decision_and_comment_errors_are_reported_together()
    {
        var versionId = await VersionAsync("InReview", "author");

        using var response = await Api.ReviewAsync(versionId, "reviewer", "Maybe", "\u0007");

        Assert.Equal(["comment", "decision"], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
    }

    /// <summary>JSON escapes, so the source shows which character is meant. NBSP and U+3000 are not trimmed by the CHECK.</summary>
    public static TheoryData<string> BlankComments => ["null", "\"\"", "\"   \"", "\"\\t\"", "\"\\r\\n\"", "\"\\u00a0\"", "\"\\u3000 \\u2028\""];

    [Theory]
    [MemberData(nameof(BlankComments))]
    public async Task Blank_comment_rejects_a_rejection_and_is_stored_as_null_on_an_approval(string comment)
    {
        var versionId = await VersionAsync("InReview", "author");

        using (var rejected = await Api.ReviewRawAsync(versionId, "reviewer", $$"""{"decision": "Rejected", "comment": {{comment}}}"""))
        {
            Assert.Equal(["comment"], ErrorKeys(await Problem.AssertAsync(rejected, 400, "validation_failed")));
        }

        Assert.Equal(0L, await ReviewCountAsync(versionId));
        Assert.Equal(0L, await DecisionEventsAsync(versionId));

        using var approved = await Api.ReviewRawAsync(versionId, "reviewer", $$"""{"decision": "Approved", "comment": {{comment}}}""");
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await ReadAsync(approved)).GetProperty("comment").ValueKind);
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM reviews WHERE version_id = @id AND comment IS NULL", ("id", versionId)));
    }

    [Fact]
    public async Task Rejection_without_a_comment_property_is_400()
    {
        var versionId = await VersionAsync("InReview", "author");

        using var response = await Api.ReviewRawAsync(versionId, "reviewer", """{"decision": "Rejected"}""");

        Assert.Equal(["comment"], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
    }

    [Theory]
    [InlineData("Approved", "\\u0000")]
    [InlineData("Approved", "a\\u0000b")]
    [InlineData("Rejected", "a\\u0000b")]
    [InlineData("Rejected", "a\\u001bb")]
    [InlineData("Rejected", "a\\u0085b")]
    [InlineData("Rejected", "a\\ud800b")]
    [InlineData("Approved", "a\\udc00")]
    public async Task Control_characters_and_unpaired_surrogates_are_400_never_500(string decision, string escaped)
    {
        var versionId = await VersionAsync("InReview", "author");

        using var response = await Api.ReviewRawAsync(versionId, "reviewer", $$"""{"decision": "{{decision}}", "comment": "{{escaped}}"}""");

        Assert.Equal(["comment"], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
        Assert.Equal("InReview", await StatusAsync(versionId));
    }

    [Fact]
    public async Task Comment_is_stored_exactly_as_sent()
    {
        const string comment = "  First line\r\nsecond\tline\n\n<b>{{ x }}</b> 'quote' – ąę 🚀  ";
        var versionId = await VersionAsync("InReview", "author");

        var review = await Api.ReviewOkAsync(versionId, "reviewer", "Rejected", comment);

        Assert.Equal(comment, review.GetProperty("comment").GetString());
        Assert.Equal(comment, (await Api.GetVersionAsync(versionId)).GetProperty("review").GetProperty("comment").GetString());
        Assert.Equal(comment, await Db.ScalarAsync<string>(Api.ConnectionString, "SELECT comment FROM reviews WHERE version_id = @id", ("id", versionId)));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("🚀")] // two UTF-16 units, one code point – the unit of PostgreSQL length()
    public async Task Length_limit_is_2000_code_points(string character)
    {
        var versionId = await VersionAsync("InReview", "author");

        using (var tooLong = await Api.ReviewAsync(versionId, "reviewer", "Rejected", string.Concat(Enumerable.Repeat(character, 2001))))
        {
            Assert.Equal(["comment"], ErrorKeys(await Problem.AssertAsync(tooLong, 400, "validation_failed")));
        }

        await Api.ReviewOkAsync(versionId, "reviewer", "Rejected", string.Concat(Enumerable.Repeat(character, 2000)));
        Assert.Equal(2000, await Db.ScalarAsync<int>(Api.ConnectionString, "SELECT length(comment) FROM reviews WHERE version_id = @id", ("id", versionId)));
    }
}
