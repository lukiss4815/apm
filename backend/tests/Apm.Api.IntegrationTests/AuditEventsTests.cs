using System.Globalization;
using System.Net;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Apm.Api.IntegrationTests.Infrastructure.ReviewApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// <c>listAuditEvents</c> (api.md §3, §7; workflow.md §4, §7): access, filters, bounds, paging, order. One host whose log is
/// filled once: system events (import and three groups without an actor), two playbooks and one host group event.
/// </summary>
public sealed class AuditEventsTests(AuditEventsTests.LogFixture log) : IClassFixture<AuditEventsTests.LogFixture>
{
    private PlaybookApi Api => log.Api;

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string[] ActionsOf(JsonElement page) => Items(page).Select(e => e.GetProperty("action").GetString()!).ToArray();

    // ---- access ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("author")]
    [InlineData("author2")]
    [InlineData("reviewer")]
    [InlineData("lead")]
    public async Task Non_admin_needs_a_playbook_id_and_reads_every_event_of_that_playbook(string user)
    {
        foreach (var query in new[] { "", $"?versionId={log.VersionA}", $"?actorId={Guid.NewGuid()}", "?action=playbook.created", "?playbookId=" })
        {
            using var response = await Api.SendAsync(user, HttpMethod.Get, $"/api/v1/audit-events{query}");
            await Problem.AssertAsync(response, 403, "forbidden");
        }

        var page = await Api.AuditAsync($"?playbookId={log.PlaybookA}", user);

        Assert.True(JsonElement.DeepEquals(await Api.AuditAsync($"?playbookId={log.PlaybookA}"), page)); // the same as an Admin sees
        Assert.All(Items(page), e => Assert.Equal(log.PlaybookA, e.GetProperty("playbookId").GetGuid()));
        Assert.Equal(["Anna Author", "Rita Reviewer"], Items(page).Select(e => e.GetProperty("actor").GetProperty("displayName").GetString()!).Distinct().Order());
        Assert.Equal(
            ["version.approved", "version.submitted", "version.validated", "version.draft_saved"],
            ActionsOf(page).Take(4));
        Assert.Equal(["playbook.created", "version.draft_created"], ActionsOf(page).Skip(4).Order()); // one instant
    }

    [Fact]
    public async Task Without_a_token_401()
    {
        using var anonymous = Api.Factory.CreateClient();
        using var response = await anonymous.GetAsync("/api/v1/audit-events?pageSize=500", TestContext.Current.CancellationToken);

        await Problem.AssertAsync(response, 401, "unauthorized");
    }

    [Fact]
    public async Task Admin_reads_everything_incl_system_events_without_an_actor()
    {
        var page = await Api.AuditAsync("?pageSize=100");
        var items = Items(page);

        Assert.Equal(await Api.CountAsync("SELECT count(*) FROM audit_events"), page.GetProperty("totalCount").GetInt64());
        Assert.Equal(page.GetProperty("totalCount").GetInt32(), items.Count);
        Assert.Equal(["items", "page", "pageSize", "totalCount"], PropertyNames(page));
        Assert.All(items, e => Assert.Equal(
            ["id", "occurredAt", "actor", "action", "entityType", "entityId", "playbookId", "versionId", "details"], PropertyNames(e)));

        var system = items.Where(e => e.GetProperty("actor").ValueKind == JsonValueKind.Null).ToList();
        Assert.Equal(
            ["host_group.created", "host_group.created", "host_group.created", "module.imported"],
            system.Select(e => e.GetProperty("action").GetString()).Order(StringComparer.Ordinal));
        Assert.All(system, e => Assert.Equal(JsonValueKind.Null, e.GetProperty("playbookId").ValueKind));
        Assert.Contains(items, e => e.GetProperty("action").GetString() == "host_group.updated"
                                    && e.GetProperty("actor").GetProperty("displayName").GetString() == "Ada Admin");
    }

    // ---- filters --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Filters_are_combined_with_and()
    {
        var reviewerId = (await Api.GetAsync("/api/v1/me", "reviewer")).GetProperty("id").GetGuid();

        Assert.Equal(["version.approved"], ActionsOf(await Api.AuditAsync($"?actorId={reviewerId}&playbookId={log.PlaybookA}")));
        Assert.Equal(["version.submitted"], ActionsOf(await Api.AuditAsync($"?versionId={log.VersionB}&action=version.submitted")));
        var submitted = Items(await Api.AuditAsync("?action=version.submitted&pageSize=100"));
        Assert.Superset(new HashSet<Guid> { log.VersionA, log.VersionB }, submitted.Select(e => e.GetProperty("versionId").GetGuid()).ToHashSet());
        Assert.All(submitted, e => Assert.Equal("version.submitted", e.GetProperty("action").GetString()));
        Assert.Empty(Items(await Api.AuditAsync($"?actorId={reviewerId}&action=version.submitted")));

        // A version of another playbook: both filters apply.
        Assert.Empty(Items(await Api.AuditAsync($"?playbookId={log.PlaybookA}&versionId={log.VersionB}", "author")));
    }

    [Fact]
    public async Task Unknown_ids_are_an_empty_page_not_404()
    {
        foreach (var query in new[] { $"?playbookId={Guid.NewGuid()}", $"?playbookId={log.PlaybookA}&versionId={Guid.NewGuid()}", $"?playbookId={log.PlaybookA}&actorId={Guid.NewGuid()}" })
        {
            var page = await Api.AuditAsync(query, "author");
            Assert.Empty(Items(page));
            Assert.Equal(0, page.GetProperty("totalCount").GetInt32());
        }
    }

    [Fact]
    public async Task From_is_inclusive_and_to_exclusive()
    {
        var submitted = log.SubmittedA;
        var prefix = $"?playbookId={log.PlaybookA}";

        Assert.Equal(["version.approved", "version.submitted"], ActionsOf(await Api.AuditAsync($"{prefix}&from={Iso(submitted)}")));
        Assert.DoesNotContain("version.submitted", ActionsOf(await Api.AuditAsync($"{prefix}&to={Iso(submitted)}")));
        Assert.Contains("version.validated", ActionsOf(await Api.AuditAsync($"{prefix}&to={Iso(submitted)}")));
        Assert.Equal(["version.submitted"], ActionsOf(await Api.AuditAsync($"{prefix}&from={Iso(submitted)}&to={Iso(submitted.AddSeconds(1))}")));
        Assert.Empty(Items(await Api.AuditAsync($"{prefix}&from={Iso(submitted)}&to={Iso(submitted)}"))); // equal: an empty range

        // Adjacent ranges cover every event exactly once.
        var all = (await Api.AuditAsync(prefix)).GetProperty("totalCount").GetInt32();
        var before = (await Api.AuditAsync($"{prefix}&to={Iso(submitted)}")).GetProperty("totalCount").GetInt32();
        var after = (await Api.AuditAsync($"{prefix}&from={Iso(submitted)}")).GetProperty("totalCount").GetInt32();
        Assert.Equal(all, before + after);
    }

    [Theory]
    [InlineData("+02:00", 2)]
    [InlineData("-05:30", -5.5)]
    [InlineData("+00:00", 0)]
    public async Task An_offset_is_converted_to_utc(string offset, double hours)
    {
        var local = log.SubmittedA.UtcDateTime.AddHours(hours).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var from = Uri.EscapeDataString(local + offset);
        var to = Uri.EscapeDataString(local + ".5" + offset);

        Assert.Equal(["version.submitted"], ActionsOf(await Api.AuditAsync($"?playbookId={log.PlaybookA}&from={from}&to={to}")));
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00Z", "9999-12-31T23:59:59.9999999Z")]
    public async Task The_whole_range_of_dates_is_accepted(string from, string to)
        => Assert.NotEmpty(Items(await Api.AuditAsync($"?from={from}&to={to}")));

    // ---- invalid queries ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("page=-1", "page")]
    [InlineData("page=x", "page")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("pageSize=101", "pageSize")]
    [InlineData("playbookId=42", "playbookId")]
    [InlineData("versionId=x", "versionId")]
    [InlineData("actorId=x", "actorId")]
    [InlineData("action=version.unknown", "action")]
    [InlineData("action=Version.Approved", "action")]
    [InlineData("action=version.approved,version.rejected", "action")]
    [InlineData("action=%00", "action")]
    [InlineData("from=yesterday", "from")]
    [InlineData("from=2026-12-01", "from")]
    [InlineData("from=2026-12-01T08:00:00", "from")]
    [InlineData("from=2026-12-01T08:00:00+01:00", "from")] // an unescaped + is a space
    [InlineData("from=2026-13-01T08:00:00Z", "from")]
    [InlineData("from=2026-12-01T08:00:00Z%00", "from")]
    [InlineData("from=0001-01-01T00:00:00%2B14:00", "from")] // before the first UTC instant
    [InlineData("to=1764576000", "to")]
    [InlineData("to=2026-12-01T25:00:00Z", "to")]
    [InlineData("from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z", "to")]
    [InlineData("from=2026-12-01T10:00:00Z&to=2026-12-01T11:00:00%2B02:00", "to")] // compared as instants
    public async Task Invalid_query_values_are_400_keyed_by_the_parameter_and_win_over_the_missing_playbook_id(string query, string key)
    {
        foreach (var user in new[] { "admin", "author" }) // author: no usable playbookId either, but 400 comes first
        {
            using var response = await Api.SendAsync(user, HttpMethod.Get, $"/api/v1/audit-events?{query}");
            Assert.Equal([key], ErrorKeys(await Problem.AssertAsync(response, 400, "validation_failed")));
        }
    }

    // ---- paging and order -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Default_page_is_1_of_20_and_a_page_out_of_range_is_empty_with_the_total()
    {
        var first = await Api.AuditAsync("");
        Assert.Equal(1, first.GetProperty("page").GetInt32());
        Assert.Equal(20, first.GetProperty("pageSize").GetInt32());

        var total = first.GetProperty("totalCount").GetInt32();
        foreach (var query in new[] { $"?page={total + 1}&pageSize=1", $"?page={int.MaxValue}&pageSize=100" })
        {
            var page = await Api.AuditAsync(query);
            Assert.Empty(Items(page));
            Assert.Equal(total, page.GetProperty("totalCount").GetInt32());
        }
    }

    [Fact]
    public async Task Newest_first_with_ties_by_id_and_pages_neither_repeat_nor_skip_an_event()
    {
        var all = Items(await Api.AuditAsync("?pageSize=100"));
        var expected = all
            .OrderByDescending(e => e.GetProperty("occurredAt").GetDateTimeOffset())
            .ThenBy(e => e.GetProperty("id").GetString(), StringComparer.Ordinal) // uuid order = order of the lowercase text
            .Select(e => e.GetProperty("id").GetString()!)
            .ToList();
        Assert.True(all.GroupBy(e => e.GetProperty("occurredAt").GetRawText()).Max(g => g.Count()) >= 5, "the log needs ties");

        var paged = new List<string>();
        for (var page = 1; paged.Count < all.Count; page++)
        {
            var items = Items(await Api.AuditAsync($"?page={page}&pageSize=2"));
            Assert.NotEmpty(items);
            paged.AddRange(items.Select(e => e.GetProperty("id").GetString()!));
        }

        Assert.Equal(expected, all.Select(e => e.GetProperty("id").GetString()!));
        Assert.Equal(expected, paged);
    }

    [Fact]
    public async Task Number_of_queries_does_not_depend_on_the_page_size()
    {
        await Api.AuditAsync("?pageSize=1");
        var one = await log.Commands.CountAsync(() => Api.AuditAsync("?pageSize=1"));
        var many = await log.Commands.CountAsync(() => Api.AuditAsync("?pageSize=100"));
        var empty = await log.Commands.CountAsync(() => Api.AuditAsync($"?playbookId={Guid.NewGuid()}"));

        Assert.Equal(one, many);
        Assert.Equal(empty + 1, one); // the count, then the page with its actors
    }

    // ---- content --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Details_never_contain_comments_descriptions_params_or_yaml()
    {
        const string marker = "s3cr3t-m4rk3r";
        var playbook = await Api.CreatePlaybookAsync([log.Web], description: $"{marker} description");
        var playbookId = playbook.GetProperty("id").GetGuid();
        var versionId = PlaybookApi.VersionIdOf(playbook);
        using (var update = await Api.SendAsync("author", HttpMethod.Put, $"/api/v1/playbooks/{playbookId}", new { name = PlaybookApi.NewName(), description = $"{marker} changed" }))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        var rowVersion = PlaybookApi.RowVersionOf(await Api.GetVersionAsync(versionId));
        await Api.SaveOkAsync(versionId, PlaybookApi.Body(rowVersion, [log.Web], PlaybookApi.CommandTask(1, $"{marker} task", $"echo {marker}")));
        log.Clock.Tick();
        await Api.ValidateOkAsync(versionId);
        await Api.SubmitOkAsync(versionId);
        await Api.ReviewOkAsync(versionId, "reviewer", "Rejected", $"{marker} comment");
        Assert.Contains(marker, (await Api.GetVersionAsync(versionId)).GetProperty("review").GetProperty("comment").GetString(), StringComparison.Ordinal);

        var page = await Api.AuditAsync($"?playbookId={playbookId}&pageSize=100", "author");

        Assert.Equal(7, Items(page).Count);
        Assert.DoesNotContain(marker, page.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(marker, (await Api.AuditAsync("?pageSize=100")).GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>A host with Development seeding (system events), a standing clock and a filled log.</summary>
    public sealed class LogFixture(PostgresContainerFixture postgres) : IAsyncLifetime
    {
        private ApiFactory _factory = null!;

        public TestClock Clock { get; } = new();

        public CommandRecorder Commands { get; } = new();

        public PlaybookApi Api => new(_factory);

        public Guid Web { get; private set; }

        public Guid PlaybookA { get; private set; }

        public Guid VersionA { get; private set; }

        public Guid VersionB { get; private set; }

        /// <summary>When version A was submitted (the only event of that second in playbook A).</summary>
        public DateTimeOffset SubmittedA { get; private set; }

        public async ValueTask InitializeAsync()
        {
            _factory = new ApiFactory(
                await postgres.CreateDatabaseAsync(),
                settings: new Dictionary<string, string> { ["Database:SeedDataOnStartup"] = "true" },
                configureServices: services =>
                {
                    services.AddSingleton<TimeProvider>(Clock);
                    services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(Commands));
                });
            _ = _factory.Server;
            await WaitForSeedingAsync();

            var groups = await Api.GetAsync("/api/v1/host-groups", "admin");
            Web = groups.EnumerateArray().First(g => g.GetProperty("name").GetString() == "web").GetProperty("id").GetGuid();
            Clock.Tick();
            using (var update = await Api.SendAsync("admin", HttpMethod.Put, $"/api/v1/host-groups/{Web}", new { description = "Changed" }))
            {
                Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            }

            (PlaybookA, VersionA) = await StepAsync(() => Api.CreateGoldenDraftAtAsync(Clock, [Web]));
            await StepAsync(() => Api.ValidateOkAsync(VersionA));
            SubmittedA = Clock.GetUtcNow();
            await StepAsync(() => Api.SubmitOkAsync(VersionA));
            await StepAsync(() => Api.ReviewOkAsync(VersionA));

            // Playbook B: five events of one instant (ties).
            (_, VersionB) = await Api.CreateInReviewAsync([Web], "lead");
        }

        public ValueTask DisposeAsync() => _factory.DisposeAsync();

        private async Task<T> StepAsync<T>(Func<Task<T>> step)
        {
            var result = await step();
            Clock.Tick();
            return result;
        }

        private async Task WaitForSeedingAsync()
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                if (await Api.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.imported'") == 1)
                {
                    return;
                }

                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            Assert.Fail("The module catalog was not seeded.");
        }
    }
}

internal static class AuditLogSetup
{
    /// <summary>A golden Draft whose save is one second later than its creation.</summary>
    public static async Task<(Guid PlaybookId, Guid VersionId)> CreateGoldenDraftAtAsync(this PlaybookApi api, TestClock clock, IReadOnlyList<Guid> groups)
    {
        var playbook = await api.CreatePlaybookAsync(groups);
        var versionId = PlaybookApi.VersionIdOf(playbook);
        clock.Tick();
        var rowVersion = PlaybookApi.RowVersionOf(await api.GetVersionAsync(versionId));
        await api.SaveOkAsync(versionId, ValidationApi.GoldenBody(rowVersion, groups, ValidationApi.GoldenTasks()));
        return (playbook.GetProperty("id").GetGuid(), versionId);
    }
}
