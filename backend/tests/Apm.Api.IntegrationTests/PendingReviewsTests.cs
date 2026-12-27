using System.Net;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Apm.Api.IntegrationTests.Infrastructure.ReviewApi;

namespace Apm.Api.IntegrationTests;

/// <summary><c>listPendingReviews</c> (api.md §7, workflow.md §4): who sees what, order, groups, number of queries.</summary>
public sealed class PendingReviewsTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly TestClock _clock = new();
    private readonly CommandRecorder _commands = new();
    private ApiFactory _factory = null!;

    private PlaybookApi Api => new(_factory);

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(await postgres.CreateDatabaseAsync(), configureServices: services =>
        {
            services.AddSingleton<TimeProvider>(_clock);
            services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(_commands));
        });
        await Api.ImportModulesAsync();
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    private async Task<Guid[]> PendingIdsAsync(string user) => (await Api.PendingAsync(user)).Select(p => p.GetProperty("versionId").GetGuid()).ToArray();

    [Fact]
    public async Task Oldest_first_with_ties_by_version_id_without_the_callers_own_versions()
    {
        var web = await Api.CreateGroupAsync("web");
        Assert.Empty(await Api.PendingAsync("reviewer"));

        // Submitted at one instant (the clock stands still) by three authors, then one older-created but later-submitted.
        var (_, late) = await Api.CreateGoldenDraftAsync([web], "author");
        await Api.ValidateOkAsync(late, "author");
        var ties = new List<(string Author, Guid VersionId)>();
        foreach (var author in new[] { "author", "lead", "admin", "author2", "author", "lead" })
        {
            ties.Add((author, (await Api.CreateInReviewAsync([web], author)).VersionId));
        }

        _clock.Tick();
        await Api.SubmitOkAsync(late, "author");

        // uuid order of PostgreSQL = byte order = order of the lowercase text.
        Guid[] Expected(string user) =>
            [.. ties.Where(t => t.Author != user).Select(t => t.VersionId).OrderBy(id => id.ToString(), StringComparer.Ordinal), late];

        Assert.Equal(Expected("reviewer"), await PendingIdsAsync("reviewer"));
        Assert.Equal(Expected("lead"), await PendingIdsAsync("lead"));   // own versions left out
        Assert.Equal(Expected("admin"), await PendingIdsAsync("admin")); // also for an Admin

        // Drafts and decided versions are not pending.
        await Api.CreateGoldenDraftAsync([web], "author");
        await Api.ReviewOkAsync(late, "reviewer", "Rejected", "No.");
        await Api.ReviewOkAsync(ties[0].VersionId, "lead");
        Guid[] decided = [late, ties[0].VersionId];
        Assert.Equal(Expected("reviewer").Except(decided), await PendingIdsAsync("reviewer"));
    }

    [Fact]
    public async Task Item_has_the_contract_shape_and_groups_in_position_order_incl_an_archived_one()
    {
        var (web, database, cache) = (await Api.CreateGroupAsync("web"), await Api.CreateGroupAsync("database"), await Api.CreateGroupAsync("cache"));
        var (playbookId, versionId) = await Api.CreateInReviewAsync([web, cache, database]);
        await Api.ArchiveGroupAsync(cache);

        var item = Assert.Single(await Api.PendingAsync());

        Assert.Equal(["versionId", "playbookId", "playbookName", "versionNumber", "targetGroups", "author", "submittedAt"], PropertyNames(item));
        Assert.Equal(versionId, item.GetProperty("versionId").GetGuid());
        Assert.Equal(playbookId, item.GetProperty("playbookId").GetGuid());
        Assert.Equal((await Api.GetPlaybookAsync(playbookId)).GetProperty("name").GetString(), item.GetProperty("playbookName").GetString());
        Assert.Equal(1, item.GetProperty("versionNumber").GetInt32());
        Assert.Equal(["web", "cache", "database"], item.GetProperty("targetGroups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
        Assert.Equal("Anna Author", item.GetProperty("author").GetProperty("displayName").GetString());
        Assert.Equal(_clock.GetUtcNow(), item.GetProperty("submittedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Needs_the_reviewer_role()
    {
        foreach (var user in new[] { "author", "author2" })
        {
            using var response = await Api.SendAsync(user, HttpMethod.Get, "/api/v1/reviews/pending");
            await Problem.AssertAsync(response, 403, "forbidden");
        }

        using (var client = Api.As("admin"))
        {
            client.DefaultRequestHeaders.Add("X-Test-Roles", "Admin,Author");
            using var response = await client.GetAsync("/api/v1/reviews/pending", TestContext.Current.CancellationToken);
            await Problem.AssertAsync(response, 403, "forbidden");
        }

        using var anonymous = _factory.CreateClient();
        using var unauthorized = await anonymous.GetAsync("/api/v1/reviews/pending", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task Number_of_queries_does_not_grow_with_the_list()
    {
        var (web, database) = (await Api.CreateGroupAsync("web"), await Api.CreateGroupAsync("database"));
        await Api.PendingAsync(); // provisions the reviewer
        var empty = await _commands.CountAsync(() => Api.PendingAsync());

        await Api.CreateInReviewAsync([web], "author");
        var one = await _commands.CountAsync(() => Api.PendingAsync());
        foreach (var author in new[] { "author2", "lead", "admin", "author" })
        {
            await Api.CreateInReviewAsync([database, web], author);
        }

        var five = await _commands.CountAsync(() => Api.PendingAsync());

        Assert.Equal(5, (await Api.PendingAsync()).Count);
        Assert.Equal(empty + 1, one); // the versions, then their groups in one batch
        Assert.Equal(one, five);
    }
}
