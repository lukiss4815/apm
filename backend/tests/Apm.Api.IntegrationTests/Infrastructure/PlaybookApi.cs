using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Helpers for the playbook and version endpoints (B3b) on one API host. The B3 tests reach InReview, Approved and
/// Rejected with <see cref="SubmitViaSqlAsync"/> and <see cref="ReviewViaSqlAsync"/> directly in the database (B4 and B5 have
/// API helpers: <see cref="ValidationApi"/>, <see cref="ReviewApi"/>), the way the triggers allow it (successful runs of the author on exactly the frozen YAML, a review by another user).
/// </summary>
public sealed class PlaybookApi(ApiFactory factory)
{
    public const string Command = "ansible.builtin.command";
    public const string Apt = "ansible.builtin.apt";

    public ApiFactory Factory { get; } = factory;

    public string ConnectionString => Factory.ConnectionString;

    public static string NewName(string prefix = "Playbook") => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public HttpClient As(string user) => Factory.CreateClientAs(user);

    /// <summary>Imports the module catalog (modules.json + the recorded ansible-doc fixture) as admin.</summary>
    public async Task ImportModulesAsync()
    {
        using var response = await SendAsync("admin", HttpMethod.Post, "/api/v1/modules/import");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    public async Task<Guid> CreateGroupAsync(string? name = null)
    {
        name ??= "g_" + Guid.NewGuid().ToString("N")[..12];
        using var response = await SendAsync("admin", HttpMethod.Post, "/api/v1/host-groups", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    public async Task ArchiveGroupAsync(Guid id)
    {
        using var response = await SendAsync("admin", HttpMethod.Delete, $"/api/v1/host-groups/{id}");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<HttpResponseMessage> SendAsync(string user, HttpMethod method, string url, object? body = null)
    {
        using var client = As(user);
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    /// <summary>GET that must answer 200.</summary>
    public async Task<JsonElement> GetAsync(string url, string user = "author")
    {
        using var response = await SendAsync(user, HttpMethod.Get, url);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public Task<JsonElement> GetVersionAsync(Guid versionId, string user = "author") => GetAsync($"/api/v1/versions/{versionId}", user);

    public Task<JsonElement> GetPlaybookAsync(Guid playbookId, string user = "author") => GetAsync($"/api/v1/playbooks/{playbookId}", user);

    /// <summary>createPlaybook that must answer 201.</summary>
    public async Task<JsonElement> CreatePlaybookAsync(IReadOnlyList<Guid> groups, string user = "author", string? name = null, string? description = null)
    {
        using var response = await SendAsync(user, HttpMethod.Post, "/api/v1/playbooks", new { name = name ?? NewName(), description, targetGroupIds = groups });
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"createPlaybook: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>createDraft that must answer 201.</summary>
    public async Task<JsonElement> CreateDraftAsync(Guid playbookId, string user = "author")
    {
        using var response = await SendAsync(user, HttpMethod.Post, $"/api/v1/playbooks/{playbookId}/versions");
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"createDraft: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public Task<HttpResponseMessage> SaveAsync(Guid versionId, object body, string user = "author")
        => SendAsync(user, HttpMethod.Put, $"/api/v1/versions/{versionId}", body);

    /// <summary>updateDraft that must answer 200.</summary>
    public async Task<JsonElement> SaveOkAsync(Guid versionId, object body, string user = "author")
    {
        using var response = await SaveAsync(versionId, body, user);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"updateDraft: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>A <c>VersionUpdate</c> body.</summary>
    public static object Body(long rowVersion, IReadOnlyList<Guid> groups, params object[] tasks)
        => new { targetGroupIds = groups, become = false, gatherFacts = true, tasks, rowVersion };

    /// <summary>A command task (valid with <c>changedWhen</c>), optionally keeping an existing <paramref name="id"/>.</summary>
    public static object CommandTask(int position, string name, string cmd = "uptime", Guid? id = null)
        => new { id, position, name, moduleFqcn = Command, @params = new { cmd }, changedWhen = false };

    /// <summary>An apt task.</summary>
    public static object AptTask(int position, string name, string package = "nginx", Guid? id = null)
        => new { id, position, name, moduleFqcn = Apt, @params = new { name = new[] { package }, state = "present" } };

    public static Guid VersionIdOf(JsonElement playbook) => playbook.GetProperty("draftVersionId").GetGuid();

    public static long RowVersionOf(JsonElement version) => version.GetProperty("rowVersion").GetInt64();

    public static string[] Actions(JsonElement resource)
        => resource.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()!).ToArray();

    public Task<long> CountAsync(string sql, params (string, object)[] parameters) => Db.ScalarAsync<long>(ConnectionString, sql, parameters);

    /// <summary>
    /// Puts a Draft into InReview with <paramref name="yaml"/> frozen: inserts successful syntax-check and lint runs of its
    /// author on exactly that YAML, then updates the row (trigger <c>playbook_versions_guard</c> checks all of it). The
    /// Draft needs at least one task and one target group.
    /// </summary>
    public Task SubmitViaSqlAsync(Guid versionId, string yaml) => Db.ExecuteAsync(
        ConnectionString,
        """
        INSERT INTO validation_runs (id, version_id, tool, success, yaml_sha256, created_by)
        SELECT gen_random_uuid(), v.id, t.tool, true, apm_sha256_hex(@yaml), v.created_by
        FROM playbook_versions v CROSS JOIN (VALUES ('syntax-check'), ('ansible-lint')) AS t(tool)
        WHERE v.id = @id;
        UPDATE playbook_versions SET status = 'InReview', generated_yaml = @yaml, submitted_at = now() WHERE id = @id;
        """,
        ("id", versionId),
        ("yaml", yaml));

    /// <summary>Reviews an InReview version as <c>reviewer</c> (provisioned first); the trigger sets the status.</summary>
    public async Task ReviewViaSqlAsync(Guid versionId, string decision = "Approved")
    {
        _ = await GetAsync("/api/v1/me", "reviewer");
        await Db.ExecuteAsync(
            ConnectionString,
            """
            INSERT INTO reviews (id, version_id, reviewer_id, decision, comment)
            VALUES (gen_random_uuid(), @id, (SELECT user_id FROM user_identities WHERE subject = 'sub-reviewer'), @decision,
                    CASE WHEN @decision = 'Rejected' THEN 'Please fix.' END)
            """,
            ("id", versionId),
            ("decision", decision));
    }

    /// <summary>Gives a Draft one task and submits it (InReview), so a new Draft can be created.</summary>
    public async Task SubmitWithOneTaskAsync(Guid versionId, IReadOnlyList<Guid> groups, string yaml = "# frozen\n")
    {
        var version = await GetVersionAsync(versionId);
        await SaveOkAsync(versionId, Body(RowVersionOf(version), groups, CommandTask(1, "Uptime")));
        await SubmitViaSqlAsync(versionId, yaml);
    }
}

/// <summary>Class fixture: one API host on its own database with the module catalog imported and the groups web and database.</summary>
public sealed class PlaybookHostFixture(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ApiFactory? _factory;

    public ApiFactory Factory => _factory ?? throw new InvalidOperationException("Not initialized.");

    public PlaybookApi Api => new(Factory);

    public Guid Web { get; private set; }

    public Guid Database { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(await postgres.CreateDatabaseAsync());
        _ = _factory.Server;
        await Api.ImportModulesAsync();
        Web = await Api.CreateGroupAsync("web");
        Database = await Api.CreateGroupAsync("database");
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }
}
