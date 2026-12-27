using System.Data.Common;
using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using static Apm.Api.IntegrationTests.Infrastructure.PlaybookApi;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Races of <c>createReview</c>: it locks the playbook row like the other operations (database.md §6), so two reviews and an
/// archive run one after the other; the trigger closes what the lock cannot see (api.md §6.2).
/// </summary>
public sealed class ReviewConcurrencyTests(ValidationHostFixture host, PostgresContainerFixture postgres) : IClassFixture<ValidationHostFixture>
{
    private const string LockPlaybook = "SELECT 1 FROM playbooks WHERE id = @id FOR UPDATE";

    private PlaybookApi Api => host.Api;

    [Theory]
    [InlineData("reviewer", "Approved", "lead", "Rejected")]
    [InlineData("lead", "Rejected", "reviewer", "Approved")]
    [InlineData("reviewer", "Approved", "reviewer", "Approved")] // a double click
    public async Task Two_concurrent_reviews_give_one_201_one_409_one_review_and_one_event(string first, string firstDecision, string second, string secondDecision)
    {
        var (playbookId, versionId) = await Api.CreateInReviewAsync([host.Web]);

        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var winner = Api.ReviewAsync(versionId, first, firstDecision, "First");
        await held.WaitForWaitersAsync(1);
        var loser = Api.ReviewAsync(versionId, second, secondDecision, "Second");
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var winnerResponse = await winner;
        using var loserResponse = await loser;
        Assert.Equal(HttpStatusCode.Created, winnerResponse.StatusCode);
        await Problem.AssertAsync(loserResponse, 409, "version_not_in_review");

        var version = await Api.GetVersionAsync(versionId);
        Assert.Equal(firstDecision, version.GetProperty("status").GetString());
        Assert.Equal("First", version.GetProperty("review").GetProperty("comment").GetString());
        Assert.Equal(1L, await Api.CountAsync("SELECT count(*) FROM reviews WHERE version_id = @id", ("id", versionId)));
        Assert.Equal(1L, await Api.CountAsync(
            "SELECT count(*) FROM audit_events WHERE version_id = @id AND action IN ('version.approved', 'version.rejected')", ("id", versionId)));
    }

    [Fact]
    public async Task Archive_waiting_before_a_review_is_409_and_the_review_201()
    {
        var (playbookId, versionId) = await Api.CreateInReviewAsync([host.Web]);

        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var archive = Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}");
        await held.WaitForWaitersAsync(1);
        var review = Api.ReviewAsync(versionId, "reviewer");
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        await Problem.AssertAsync(await archive, 409, "playbook_has_version_in_review");
        using var reviewed = await review;
        Assert.Equal(HttpStatusCode.Created, reviewed.StatusCode);
        Assert.False((await Api.GetPlaybookAsync(playbookId)).GetProperty("isArchived").GetBoolean());
    }

    [Fact]
    public async Task Archive_waiting_behind_a_review_sees_the_decided_version_and_is_204()
    {
        var (playbookId, versionId) = await Api.CreateInReviewAsync([host.Web]);

        await using var held = await HeldLock.AcquireAsync(Api.ConnectionString, LockPlaybook, ("id", playbookId));
        var review = Api.ReviewAsync(versionId, "reviewer");
        await held.WaitForWaitersAsync(1);
        var archive = Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}");
        await held.WaitForWaitersAsync(2);
        await held.ReleaseAsync();

        using var reviewed = await review;
        using var archived = await archive;
        Assert.Equal(HttpStatusCode.Created, reviewed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        var playbook = await Api.GetPlaybookAsync(playbookId);
        Assert.True(playbook.GetProperty("isArchived").GetBoolean());
        Assert.Equal(versionId, playbook.GetProperty("latestApprovedVersion").GetProperty("versionId").GetGuid());
    }

    /// <summary>
    /// A review committed on a separate connection right before the INSERT (after the handler saw InReview): only
    /// <c>trg_reviews_check</c> can reject the second one → 409, one warning, nothing of the loser stored.
    /// </summary>
    [Fact]
    public async Task Review_committed_behind_the_handler_is_409_from_the_trigger_with_a_warning()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var interceptor = new ReviewBeforeInsert(connectionString);
        await using var factory = new ApiFactory(
            connectionString,
            configureServices: services => services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor)));
        var api = new PlaybookApi(factory);
        await api.ImportModulesAsync();
        var (playbookId, versionId) = await api.CreateInReviewAsync([await api.CreateGroupAsync("web")]);
        _ = await api.GetAsync("/api/v1/me", "lead"); // provisioned, so the interceptor can review as lead
        var updatedAt = (await api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetRawText();
        interceptor.Arm(versionId);

        using var response = await api.ReviewAsync(versionId, "reviewer", "Rejected", "Too late");

        var problem = await Problem.AssertAsync(response, 409, "version_not_in_review");
        Assert.Equal(1, interceptor.Fired);
        Assert.DoesNotContain("trg_", problem.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("Approved", (await api.GetVersionAsync(versionId)).GetProperty("status").GetString());
        Assert.Equal(1L, await api.CountAsync("SELECT count(*) FROM reviews WHERE version_id = @id", ("id", versionId)));
        Assert.Equal(0L, await api.AuditCountAsync(versionId, "version.rejected"));
        Assert.Equal(updatedAt, (await api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetRawText()); // rolled back
        var warning = Assert.Single(
            factory.Logs.Entries,
            e => e.Category == "Apm.Api.Errors.ApiExceptionHandler" && e.Message.Contains("trg_reviews_check", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
    }

    private sealed class ReviewBeforeInsert(string connectionString) : DbCommandInterceptor
    {
        private Guid? _version;
        private int _fired;

        public int Fired => _fired;

        public void Arm(Guid versionId) => _version = versionId;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (_version is not { } version
                || !command.CommandText.Contains("INSERT INTO reviews", StringComparison.OrdinalIgnoreCase)
                || Interlocked.Exchange(ref _fired, 1) == 1)
            {
                return result;
            }

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO reviews (id, version_id, reviewer_id, decision)
                VALUES (gen_random_uuid(), @id, (SELECT user_id FROM user_identities WHERE subject = 'sub-lead'), 'Approved')
                """,
                connection);
            insert.Parameters.AddWithValue("id", version);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(cancellationToken));
            return result;
        }
    }
}
