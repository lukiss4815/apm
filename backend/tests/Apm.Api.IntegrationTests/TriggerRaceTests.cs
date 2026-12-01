using System.Data.Common;
using System.Text.RegularExpressions;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// B3b criterion 6 / api.md §6.2 "Testing": a forced trigger violation through a real endpoint. A command interceptor
/// (registered only in this test host) archives the selected group on a <b>separate</b> connection right before the
/// <c>INSERT INTO playbook_version_target_groups</c> of <c>createPlaybook</c> – level 1 has already accepted the group, so
/// only the trigger <c>pvtg_group_active</c> can reject it.
/// </summary>
public sealed partial class TriggerRaceTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task Group_archived_concurrently_during_create_playbook_is_409_host_group_archived_stores_nothing_and_logs_a_warning()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        var interceptor = new ArchiveGroupBeforeTargetGroupInsert(connectionString);
        await using var factory = new ApiFactory(
            connectionString,
            configureServices: services => services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor)));
        var api = new PlaybookApi(factory);
        await api.ImportModulesAsync();
        var group = await api.CreateGroupAsync("web");
        var name = PlaybookApi.NewName("Race");
        interceptor.Arm(group);

        using var response = await api.SendAsync("author", HttpMethod.Post, "/api/v1/playbooks", new { name, targetGroupIds = new[] { group } });

        var problem = await Problem.AssertAsync(response, 409, "host_group_archived");
        Assert.Equal(1, interceptor.Fired);

        // The group was archived (separate, committed connection); the playbook, its version and its events were rolled back.
        Assert.Equal(1L, await api.CountAsync("SELECT count(*) FROM host_groups WHERE id = @id AND is_archived", ("id", group)));
        Assert.Equal(0L, await api.CountAsync("SELECT count(*) FROM playbooks"));
        Assert.Equal(0L, await api.CountAsync("SELECT count(*) FROM playbook_versions"));
        Assert.Equal(0L, await api.CountAsync("SELECT count(*) FROM playbook_version_target_groups"));
        Assert.Equal(0L, await api.CountAsync("SELECT count(*) FROM audit_events WHERE entity_type IN ('playbook', 'version')"));

        var warning = Assert.Single(
            factory.Logs.Entries,
            e => e.Category == "Apm.Api.Errors.ApiExceptionHandler" && e.Message.Contains("trg_pvtg_group_active", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.DoesNotContain("trg_pvtg_group_active", problem.GetRawText(), StringComparison.Ordinal); // no internals in the body
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Level >= LogLevel.Error && e.Category == "Apm.Api.Errors.ApiExceptionHandler");
    }

    /// <summary>One-shot: archives the armed group before the first command that inserts a target-group row.</summary>
    private sealed partial class ArchiveGroupBeforeTargetGroupInsert(string connectionString) : DbCommandInterceptor
    {
        private Guid? _group;
        private int _fired;

        public int Fired => _fired;

        public void Arm(Guid group) => _group = group;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            await ArchiveIfDueAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await ArchiveIfDueAsync(command, cancellationToken);
            return result;
        }

        private async Task ArchiveIfDueAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (_group is not { } group || !InsertTargetGroup().IsMatch(command.CommandText) || Interlocked.Exchange(ref _fired, 1) == 1)
            {
                return;
            }

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var archive = new NpgsqlCommand("UPDATE host_groups SET is_archived = true WHERE id = @id", connection);
            archive.Parameters.AddWithValue("id", group);
            Assert.Equal(1, await archive.ExecuteNonQueryAsync(cancellationToken));
        }

        [GeneratedRegex("""INSERT INTO "?playbook_version_target_groups"?""", RegexOptions.IgnoreCase)]
        private static partial Regex InsertTargetGroup();
    }
}
