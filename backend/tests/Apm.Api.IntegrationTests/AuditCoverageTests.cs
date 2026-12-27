using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// B5 criterion 3 and its follow-up table: for <b>each</b> operation of the API, exactly the audit events of workflow.md §2 and
/// §7 – every new row of <c>audit_events</c> is compared (action, entity, playbook, version, actor, details). Changes that
/// change nothing and failed requests write none. <see cref="Every_operation_of_the_api_has_a_row"/> keeps the table complete.
/// </summary>
public sealed class AuditCoverageTests(AuditCoverageTests.CoverageFixture fixture) : IClassFixture<AuditCoverageTests.CoverageFixture>
{
    private ModuleHost Host => fixture.Host;

    private PlaybookApi Api => new(Host.Factory);

    private Guid Web => fixture.Web;

    /// <summary>One expected event; <c>Details</c> is the exact JSON.</summary>
    private sealed record Event(string Action, string EntityType, string EntityId, Guid? PlaybookId, Guid? VersionId, string Actor, string Details);

    private static Event OfVersion(string action, Guid playbookId, Guid versionId, string actor, string details = "{}")
        => new(action, "version", versionId.ToString(), playbookId, versionId, actor, details);

    private static Event OfPlaybook(string action, Guid playbookId, string actor, string details = "{}")
        => new(action, "playbook", playbookId.ToString(), playbookId, null, actor, details);

    private static Dictionary<string, Func<AuditCoverageTests, Task>> Table => new()
    {
        ["getMe"] = t => t.ReadAsync("author", "/api/v1/me"),
        ["listHostGroups"] = t => t.ReadAsync("admin", "/api/v1/host-groups?includeArchived=true"),
        ["createHostGroup"] = t => t.CreateHostGroupAsync(),
        ["updateHostGroup"] = t => t.UpdateHostGroupAsync(),
        ["archiveHostGroup"] = t => t.ArchiveHostGroupAsync(),
        ["listModules"] = t => t.ReadAsync("admin", "/api/v1/modules?includeDisabled=true"),
        ["getModule"] = t => t.ReadAsync("author", "/api/v1/modules/ansible.builtin.copy"),
        ["updateModuleSettings"] = t => t.UpdateModuleSettingsAsync(),
        ["importModules"] = t => t.ImportModulesAsync(),
        ["listPlaybooks"] = t => t.ReadAsync("author", "/api/v1/playbooks"),
        ["createPlaybook"] = t => t.CreatePlaybookAsync(),
        ["getPlaybook"] = async t => await t.ReadAsync("author", $"/api/v1/playbooks/{(await t.DraftAsync()).PlaybookId}"),
        ["updatePlaybook"] = t => t.UpdatePlaybookAsync(),
        ["archivePlaybook"] = t => t.ArchivePlaybookAsync(),
        ["listVersions"] = async t => await t.ReadAsync("author", $"/api/v1/playbooks/{(await t.DraftAsync()).PlaybookId}/versions"),
        ["createDraft"] = t => t.CreateDraftAsync(),
        ["getVersion"] = async t => await t.ReadAsync("author", $"/api/v1/versions/{(await t.DraftAsync()).VersionId}"),
        ["updateDraft"] = t => t.UpdateDraftAsync(),
        ["deleteDraft"] = t => t.DeleteDraftAsync(),
        ["previewVersionYaml"] = t => t.PreviewAsync(),
        ["downloadVersionYaml"] = t => t.DownloadAsync(),
        ["listValidations"] = async t => await t.ReadAsync("author", $"/api/v1/versions/{(await t.DraftAsync()).VersionId}/validations"),
        ["validateVersion"] = t => t.ValidateAsync(),
        ["submitVersion"] = t => t.SubmitAsync(),
        ["createReview"] = t => t.CreateReviewAsync(),
        ["listPendingReviews"] = t => t.ReadAsync("reviewer", "/api/v1/reviews/pending"),
        ["listAuditEvents"] = t => t.ReadAsync("admin", "/api/v1/audit-events"),
    };

    public static TheoryData<string> Operations => new(Table.Keys);

    [Theory]
    [MemberData(nameof(Operations))]
    public Task Operation_writes_exactly_its_audit_events(string operationId) => Table[operationId](this);

    [Fact]
    public void Every_operation_of_the_api_has_a_row()
    {
        var operations = Host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("api/v1/", StringComparison.Ordinal) && !e.RoutePattern.RawText.StartsWith("api/v1/_test", StringComparison.Ordinal))
            .Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? e.RoutePattern.RawText!)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(27, operations.Count);
        Assert.Equal(operations, Table.Keys.Order(StringComparer.Ordinal));
    }

    // ---- host groups, modules -------------------------------------------------------------------------------------

    private async Task CreateHostGroupAsync()
    {
        const string url = "/api/v1/host-groups";
        var name = NewGroupName();
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Post, url, new { name }), 201, body =>
            [new("host_group.created", "host_group", body.GetProperty("id").GetString()!, null, null, "admin", Json(new { name }))]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url, new { name = NewGroupName() }), 403);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url, new { name = "Not valid" }), 400);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url, new { name }), 409);
    }

    private async Task UpdateHostGroupAsync()
    {
        var name = NewGroupName();
        var id = await Api.CreateGroupAsync(name);
        var url = $"/api/v1/host-groups/{id}";
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Put, url, new { description = "New" }), 200, _ =>
            [new("host_group.updated", "host_group", id.ToString(), null, null, "admin", Json(new { name }))]);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Put, url, new { description = "New" }), 200); // no change
        await ExpectNoneAsync(() => SendAsync("lead", HttpMethod.Put, url, new { description = "Other" }), 403);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Put, $"/api/v1/host-groups/{Guid.NewGuid()}", new { description = "x" }), 404);
        await Api.ArchiveGroupAsync(id);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Put, url, new { description = "Other" }), 409);
    }

    private async Task ArchiveHostGroupAsync()
    {
        var name = NewGroupName();
        var id = await Api.CreateGroupAsync(name);
        var url = $"/api/v1/host-groups/{id}";
        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Delete, url), 403);
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Delete, url), 204, _ =>
            [new("host_group.archived", "host_group", id.ToString(), null, null, "admin", Json(new { name }))]);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Delete, url), 409);
    }

    private async Task UpdateModuleSettingsAsync()
    {
        const string fqcn = "ansible.builtin.cron";
        const string url = $"/api/v1/modules/{fqcn}";
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Patch, url, new { isEnabled = true }), 200); // no change
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Patch, url, new { isEnabled = false }), 403);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Patch, url, new { }), 400);
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Patch, "/api/v1/modules/ansible.builtin.unknown", new { isEnabled = false }), 404);
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Patch, url, new { isEnabled = false }), 200, _ =>
            [new("module.disabled", "module", fqcn, null, null, "admin", "{}")]);
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Patch, url, new { isEnabled = true }), 200, _ =>
            [new("module.enabled", "module", fqcn, null, null, "admin", "{}")]);
    }

    private async Task ImportModulesAsync()
    {
        const string url = "/api/v1/modules/import";
        Event Imported(int count) => new("module.imported", "module", "*", null, null, "admin", Json(new { imported = count, ansibleCore = "2.22.0" }));

        await ExpectAsync(() => SendAsync("admin", HttpMethod.Post, url), 200, _ => [Imported(21)]);
        await ExpectNoneAsync(() => SendAsync("lead", HttpMethod.Post, url), 403);

        Host.Tooling.FailWith = HttpStatusCode.ServiceUnavailable;
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url), 503);
        Host.Tooling.FailWith = null;
        Host.Tooling.AnsibleCore = "2.21.0";
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url), 409);
        Host.Tooling.AnsibleCore = "2.22.0";

        // Modules that left modules.json are disabled, one event each.
        string[] removed = ["ansible.builtin.debug", "ansible.builtin.dnf"];
        Host.ChangeConfig(config =>
        {
            foreach (var fqcn in removed)
            {
                config["modules"]!.AsArray().Remove(ModuleHost.Module(config, fqcn));
            }
        });
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Post, url), 200, _ =>
            [Imported(19), .. removed.Select(fqcn => new Event("module.disabled", "module", fqcn, null, null, "admin", "{}"))]);

        // Leave the shared catalog as it was.
        Host.ChangeConfig(_ => { });
        await Api.ImportModulesAsync();
        foreach (var fqcn in removed)
        {
            using var enabled = await SendAsync("admin", HttpMethod.Patch, $"/api/v1/modules/{fqcn}", new { isEnabled = true });
            Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        }
    }

    // ---- playbooks ------------------------------------------------------------------------------------------------

    private async Task CreatePlaybookAsync()
    {
        const string url = "/api/v1/playbooks";
        var name = NewName();
        await ExpectAsync(() => SendAsync("author", HttpMethod.Post, url, new { name, targetGroupIds = new[] { Web } }), 201, body =>
        [
            OfPlaybook("playbook.created", body.GetProperty("id").GetGuid(), "author", Json(new { name })),
            OfVersion("version.draft_created", body.GetProperty("id").GetGuid(), VersionIdOf(body), "author", Json(new { versionNumber = 1, parentVersionId = (string?)null })),
        ]);
        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Post, url, new { name, targetGroupIds = new[] { Web } }), 403);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url, new { name = "", targetGroupIds = new[] { Web } }), 400);
    }

    private async Task UpdatePlaybookAsync()
    {
        var (playbookId, _) = await DraftAsync();
        var url = $"/api/v1/playbooks/{playbookId}";
        var name = NewName("Renamed");
        await ExpectAsync(() => SendAsync("author", HttpMethod.Put, url, new { name }), 200, _ =>
            [OfPlaybook("playbook.updated", playbookId, "author", """{"changed":["name"]}""")]);
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Put, url, new { name = NewName("Again"), description = "New" }), 200, _ =>
            [OfPlaybook("playbook.updated", playbookId, "admin", """{"changed":["name","description"]}""")]);
        var current = await Api.GetPlaybookAsync(playbookId);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, url, new { name = current.GetProperty("name").GetString(), description = "New" }), 200); // no change
        await ExpectNoneAsync(() => SendAsync("author2", HttpMethod.Put, url, new { name }), 403);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, url, new { name = " " }), 400);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, $"/api/v1/playbooks/{Guid.NewGuid()}", new { name }), 404);
    }

    private async Task ArchivePlaybookAsync()
    {
        var (inReview, _) = await Api.CreateInReviewAsync([Web]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{inReview}"), 409);

        var (playbookId, _) = await DraftAsync();
        await ExpectNoneAsync(() => SendAsync("author2", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"), 403);
        await ExpectAsync(() => SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"), 204, _ =>
            [OfPlaybook("playbook.archived", playbookId, "author")]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"), 409);
    }

    // ---- versions -------------------------------------------------------------------------------------------------

    private async Task CreateDraftAsync()
    {
        var (playbookId, v1) = await Api.CreateInReviewAsync([Web]);
        var url = $"/api/v1/playbooks/{playbookId}/versions";
        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Post, url), 403);
        await ExpectAsync(() => SendAsync("author2", HttpMethod.Post, url), 201, body =>
            [OfVersion("version.draft_created", playbookId, body.GetProperty("id").GetGuid(), "author2", Json(new { versionNumber = 2, parentVersionId = v1 }))]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url), 409);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, $"/api/v1/playbooks/{Guid.NewGuid()}/versions"), 404);
    }

    private async Task UpdateDraftAsync()
    {
        var (playbookId, versionId) = await DraftAsync();
        async Task<object> BodyAsync(string task = "Uptime") => Body(RowVersionOf(await Api.GetVersionAsync(versionId)), [Web], CommandTask(1, task));
        var url = $"/api/v1/versions/{versionId}";

        var body = await BodyAsync();
        await ExpectAsync(() => SendAsync("author", HttpMethod.Put, url, body), 200, _ =>
            [OfVersion("version.draft_saved", playbookId, versionId, "author", """{"taskCount":1}""")]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, url, body), 409); // stale rowVersion
        var invalid = await BodyAsync("");
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, url, invalid), 400);
        await ExpectNoneAsync(() => SendAsync("author2", HttpMethod.Put, url, body), 403);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Put, $"/api/v1/versions/{Guid.NewGuid()}", body), 404);
        var unchanged = await BodyAsync();
        await ExpectAsync(() => SendAsync("author", HttpMethod.Put, url, unchanged), 200, _ => // a save always counts
            [OfVersion("version.draft_saved", playbookId, versionId, "author", """{"taskCount":1}""")]);
    }

    private async Task DeleteDraftAsync()
    {
        var (playbookId, v1) = await Api.CreateInReviewAsync([Web]);
        var v2 = (await Api.CreateDraftAsync(playbookId)).GetProperty("id").GetGuid();
        await ExpectNoneAsync(() => SendAsync("author2", HttpMethod.Delete, $"/api/v1/versions/{v2}"), 403);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v1}"), 409);
        await ExpectAsync(() => SendAsync("admin", HttpMethod.Delete, $"/api/v1/versions/{v2}"), 204, _ =>
            [OfVersion("version.draft_deleted", playbookId, v2, "admin", """{"versionNumber":2}""")]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v2}"), 404);
    }

    private async Task PreviewAsync()
    {
        var (_, versionId) = await DraftAsync();
        var url = $"/api/v1/versions/{versionId}/preview";
        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Post, url, new { targetGroupIds = new[] { Web }, become = false, gatherFacts = true, tasks = new[] { CommandTask(1, "Uptime") } }), 200);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url, new { }), 400);
    }

    private async Task DownloadAsync()
    {
        var (_, draft) = await DraftAsync();
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{draft}/yaml"), 200);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{Guid.NewGuid()}/yaml"), 404);

        var (_, rejected) = await Api.CreateInReviewAsync([Web]);
        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Get, $"/api/v1/versions/{rejected}/yaml"), 200); // InReview
        await Api.ReviewOkAsync(rejected, "reviewer", "Rejected", "No.");
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{rejected}/yaml"), 200);

        var (playbookId, approved) = await Api.CreateInReviewAsync([Web]);
        await Api.ReviewOkAsync(approved);
        await ExpectAsync(() => SendAsync("author2", HttpMethod.Get, $"/api/v1/versions/{approved}/yaml"), 200, _ =>
            [OfVersion("version.downloaded", playbookId, approved, "author2")]);
    }

    private async Task ValidateAsync()
    {
        var (playbookId, versionId) = await DraftAsync();
        var url = $"/api/v1/versions/{versionId}/validations";
        Event Validated(JsonElement body, bool syntaxCheck, bool? ansibleLint) => OfVersion(
            "version.validated", playbookId, versionId, "author",
            Json(new { yamlSha256 = body.GetProperty("runs")[0].GetProperty("yamlSha256").GetString(), syntaxCheck, ansibleLint }));

        await ExpectAsync(() => SendAsync("author", HttpMethod.Post, url), 200, body => [Validated(body, true, true)]);
        Host.Tooling.ValidateResponder = _ => StubToolingHandler.LintFailing(StubToolingHandler.Issue(1, "x", "y"));
        await ExpectAsync(() => SendAsync("author", HttpMethod.Post, url), 200, body => [Validated(body, true, false)]);
        Host.Tooling.ValidateResponder = _ => StubToolingHandler.SyntaxFailing(StubToolingHandler.Issue(1, "syntax-check", "y"));
        await ExpectAsync(() => SendAsync("author", HttpMethod.Post, url), 200, body => [Validated(body, false, null)]);

        Host.Tooling.ResetValidate();
        Host.Tooling.ValidateFailWith = HttpStatusCode.ServiceUnavailable;
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url), 503);
        Host.Tooling.ResetValidate();
        await ExpectNoneAsync(() => SendAsync("author2", HttpMethod.Post, url), 403);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{Guid.NewGuid()}/validations"), 404);
        var (_, inReview) = await Api.CreateInReviewAsync([Web]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{inReview}/validations"), 409);
    }

    /// <summary>The rate limit of the shared host is out of reach, so 429 has its own host.</summary>
    [Fact]
    public async Task Rate_limited_validation_writes_nothing()
    {
        await using var limited = await ModuleHost.StartAsync(fixture.Postgres, new Dictionary<string, string> { ["RateLimiting:Validation:PermitLimit"] = "1" });
        await limited.ImportAsync();
        var api = new PlaybookApi(limited.Factory);
        var (_, versionId) = await api.CreateGoldenDraftAsync([await api.CreateGroupAsync("web")]);
        await api.ValidateOkAsync(versionId);

        await Problem.AssertAsync(await api.ValidateAsync(versionId), 429, "rate_limited");

        Assert.Equal(1L, await api.AuditCountAsync(versionId, "version.validated"));
    }

    private async Task SubmitAsync()
    {
        var (playbookId, versionId) = await DraftAsync();
        var url = $"/api/v1/versions/{versionId}/submit";
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url), 409); // not validated
        var hash = (await Api.ValidateOkAsync(versionId)).GetProperty("runs")[0].GetProperty("yamlSha256").GetString();
        await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url), 403);
        await ExpectAsync(() => SendAsync("author", HttpMethod.Post, url), 200, _ =>
            [OfVersion("version.submitted", playbookId, versionId, "author", Json(new { yamlSha256 = hash }))]);
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url), 409);
        var empty = VersionIdOf(await Api.CreatePlaybookAsync([Web]));
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{empty}/submit"), 400); // no task
        await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, $"/api/v1/versions/{Guid.NewGuid()}/submit"), 404);
    }

    private async Task CreateReviewAsync()
    {
        foreach (var (decision, action, reviewer) in new[] { ("Approved", "version.approved", "admin"), ("Rejected", "version.rejected", "reviewer") })
        {
            var (playbookId, versionId) = await Api.CreateInReviewAsync([Web], "lead");
            var url = $"/api/v1/versions/{versionId}/reviews";
            await ExpectNoneAsync(() => SendAsync("author", HttpMethod.Post, url, new { decision }), 403);
            await ExpectNoneAsync(() => SendAsync("lead", HttpMethod.Post, url, new { decision, comment = "Mine" }), 403);
            await ExpectNoneAsync(() => SendAsync(reviewer, HttpMethod.Post, url, new { decision = "Rejected" }), 400);
            await ExpectAsync(() => SendAsync(reviewer, HttpMethod.Post, url, new { decision, comment = "Never in the audit log" }), 201, body =>
                [OfVersion(action, playbookId, versionId, reviewer, Json(new { reviewId = body.GetProperty("id").GetString() }))]);
            await ExpectNoneAsync(() => SendAsync("admin", HttpMethod.Post, url, new { decision }), 409);
        }

        await ExpectNoneAsync(() => SendAsync("reviewer", HttpMethod.Post, $"/api/v1/versions/{Guid.NewGuid()}/reviews", new { decision = "Approved" }), 404);
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private Task<(Guid PlaybookId, Guid VersionId)> DraftAsync() => Api.CreateGoldenDraftAsync([Web]);

    private static string NewGroupName() => "g_" + Guid.NewGuid().ToString("N")[..12];

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private Task ReadAsync(string user, string url) => ExpectNoneAsync(() => SendAsync(user, HttpMethod.Get, url), 200);

    private async Task<HttpResponseMessage> SendAsync(string user, HttpMethod method, string url, object? body = null)
    {
        using var client = Host.As(user);
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private Task ExpectNoneAsync(Func<Task<HttpResponseMessage>> request, int status) => ExpectAsync(request, status, _ => []);

    /// <summary>Runs one request and compares every audit row it added with <paramref name="expected"/> (built from the response body).</summary>
    private async Task ExpectAsync(Func<Task<HttpResponseMessage>> request, int status, Func<JsonElement, IReadOnlyList<Event>> expected)
    {
        var before = (await EventsAsync()).Keys.ToHashSet();

        using var response = await request();

        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True((int)response.StatusCode == status, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: expected {status}, got {(int)response.StatusCode} {text}");
        var body = response.Content.Headers.ContentType?.MediaType == "application/json" ? JsonDocument.Parse(text).RootElement : default;
        var added = (await EventsAsync()).Where(e => !before.Contains(e.Key)).Select(e => e.Value);
        Assert.Equal(Sorted(expected(body)), Sorted(added));
    }

    private static List<Event> Sorted(IEnumerable<Event> events) => events
        .Select(e => e with { Details = Canonical(e.Details) })
        .OrderBy(e => e.Action, StringComparer.Ordinal).ThenBy(e => e.EntityId, StringComparer.Ordinal).ToList();

    /// <summary>jsonb does not keep the key order.</summary>
    private static string Canonical(string json) => string.Join(",", JsonDocument.Parse(json).RootElement.EnumerateObject()
        .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name}={JsonSerializer.Serialize(p.Value)}"));

    private async Task<Dictionary<Guid, Event>> EventsAsync()
    {
        await using var connection = new NpgsqlConnection(Host.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT e.id, e.action, e.entity_type, e.entity_id, e.playbook_id, e.version_id, coalesce(replace(i.subject, 'sub-', ''), 'system'), e.details::text
            FROM audit_events e LEFT JOIN user_identities i ON i.user_id = e.actor_id
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var events = new Dictionary<Guid, Event>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            events.Add(reader.GetGuid(0), new Event(
                reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.IsDBNull(5) ? null : reader.GetGuid(5),
                reader.GetString(6), reader.GetString(7)));
        }

        return events;
    }

    /// <summary>One host with its own modules.json (importModules changes it), the catalog imported and the group web.</summary>
    public sealed class CoverageFixture(PostgresContainerFixture postgres) : IAsyncLifetime
    {
        public PostgresContainerFixture Postgres { get; } = postgres;

        public ModuleHost Host { get; private set; } = null!;

        public Guid Web { get; private set; }

        public async ValueTask InitializeAsync()
        {
            Host = await ModuleHost.StartAsync(Postgres);
            await Host.ImportAsync();
            Web = await new PlaybookApi(Host.Factory).CreateGroupAsync("web");
        }

        public ValueTask DisposeAsync() => Host.DisposeAsync();
    }
}
