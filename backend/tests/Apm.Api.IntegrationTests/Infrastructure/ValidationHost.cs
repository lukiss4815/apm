using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// A <see cref="TimeProvider"/> that stands still until <see cref="Advance"/> is called. Validation runs of one request
/// share one <c>created_at</c> and "latest run" has no tie-break, so tests advance it between validations of one version
/// (ansible-integration.md §6.3, database.md §6).
/// </summary>
public sealed class TestClock : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).Ticks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);

    /// <summary>One second – enough to order the runs of two validate requests.</summary>
    public void Tick() => Advance(TimeSpan.FromSeconds(1));
}

/// <summary>
/// Class fixture of the B4 tests: like <see cref="PlaybookHostFixture"/> (modules imported, groups web and database), plus
/// a <see cref="TestClock"/> as the host's <see cref="TimeProvider"/>.
/// </summary>
public sealed class ValidationHostFixture(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ApiFactory? _factory;

    public TestClock Clock { get; } = new();

    public ApiFactory Factory => _factory ?? throw new InvalidOperationException("Not initialized.");

    public PlaybookApi Api => new(Factory);

    public StubToolingHandler Tooling => Factory.Tooling;

    public Guid Web { get; private set; }

    public Guid Database { get; private set; }

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(await postgres.CreateDatabaseAsync(), configureServices: s => s.AddSingleton<TimeProvider>(Clock));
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

/// <summary>Helpers for validate, submit and the validation history (B4).</summary>
public static class ValidationApi
{
    /// <summary>The four tasks of the golden playbook (reference/examples/install-nginx.input.json).</summary>
    public static object[] GoldenTasks(string aptState = "present") =>
    [
        new
        {
            position = 1,
            name = "Install nginx package",
            moduleFqcn = "ansible.builtin.apt",
            @params = new { name = new[] { "nginx" }, state = aptState, update_cache = true },
            condition = new { fact = "os_family", @operator = "==", value = "Debian" },
        },
        new
        {
            position = 2,
            name = "Upload {{ site }} configuration",
            moduleFqcn = "ansible.builtin.copy",
            @params = new { content = "server {\n    listen 80;\n    # {{ not a variable }}\n}\n", dest = "/etc/nginx/conf.d/app.conf", mode = "0644" },
        },
        new
        {
            position = 3,
            name = "Check configuration",
            moduleFqcn = "ansible.builtin.command",
            @params = new { cmd = "nginx -t" },
            changedWhen = false,
        },
        new
        {
            position = 4,
            name = "Start nginx",
            moduleFqcn = "ansible.builtin.service",
            @params = new { name = "nginx", state = "started", enabled = true },
            become = true,
        },
    ];

    /// <summary>A <c>VersionUpdate</c> with the golden play settings (become, gatherFacts) and the given tasks.</summary>
    public static object GoldenBody(long rowVersion, IReadOnlyList<Guid> groups, object[] tasks)
        => new { targetGroupIds = groups, become = true, gatherFacts = true, tasks, rowVersion };

    /// <summary>A new playbook whose Draft v1 holds the golden content; returns (playbookId, versionId).</summary>
    public static async Task<(Guid PlaybookId, Guid VersionId)> CreateGoldenDraftAsync(this PlaybookApi api, IReadOnlyList<Guid> groups, string user = "author")
    {
        var playbook = await api.CreatePlaybookAsync(groups, user, name: PlaybookApi.NewName("Install nginx"));
        var versionId = PlaybookApi.VersionIdOf(playbook);
        var version = await api.GetVersionAsync(versionId, user);
        await api.SaveOkAsync(versionId, GoldenBody(PlaybookApi.RowVersionOf(version), groups, GoldenTasks()), user);
        return (playbook.GetProperty("id").GetGuid(), versionId);
    }

    public static Task<HttpResponseMessage> ValidateAsync(this PlaybookApi api, Guid versionId, string user = "author")
        => api.SendAsync(user, HttpMethod.Post, $"/api/v1/versions/{versionId}/validations");

    /// <summary>validateVersion that must answer 200.</summary>
    public static async Task<JsonElement> ValidateOkAsync(this PlaybookApi api, Guid versionId, string user = "author")
    {
        using var response = await api.ValidateAsync(versionId, user);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"validateVersion: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public static Task<HttpResponseMessage> SubmitAsync(this PlaybookApi api, Guid versionId, string user = "author")
        => api.SendAsync(user, HttpMethod.Post, $"/api/v1/versions/{versionId}/submit");

    public static Task<JsonElement> ListValidationsAsync(this PlaybookApi api, Guid versionId, string user = "author")
        => api.GetAsync($"/api/v1/versions/{versionId}/validations", user);

    public static Task<long> RunCountAsync(this PlaybookApi api, Guid versionId)
        => api.CountAsync("SELECT count(*) FROM validation_runs WHERE version_id = @id", ("id", versionId));

    public static Task<long> AuditCountAsync(this PlaybookApi api, Guid versionId, string action)
        => api.CountAsync("SELECT count(*) FROM audit_events WHERE version_id = @id AND action = @action", ("id", versionId), ("action", action));

    public static string StatusOf(JsonElement version) => version.GetProperty("validation").GetProperty("status").GetString()!;

    /// <summary>1-based line number of the <paramref name="occurrence"/>-th line of <paramref name="yaml"/> that contains <paramref name="text"/>.</summary>
    public static int LineOf(string yaml, string text, int occurrence = 1)
    {
        var lines = yaml.Split('\n');
        var seen = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(text, StringComparison.Ordinal) && ++seen == occurrence)
            {
                return i + 1;
            }
        }

        throw new InvalidOperationException($"'{text}' (#{occurrence}) not in the YAML:\n{yaml}");
    }

    public static string Sha256Hex(string text)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new System.Text.UTF8Encoding(false).GetBytes(text)));
}
