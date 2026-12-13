using System.Data.Common;
using System.Net;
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
/// <c>submitVersion</c> (B4 criteria 3 and 4; api.md §3 and §4 <i>Submit</i>, ansible-integration.md §5.3, D-16 (7)–(10)):
/// level 1 → <c>host_group_archived</c> → <c>validation_required</c>, the frozen YAML equals the validated one, and the
/// trigger branches of the submit UPDATE map by function and message.
/// </summary>
public sealed partial class SubmitTests : IClassFixture<ValidationHostFixture>
{
    private readonly ValidationHostFixture _host;
    private readonly PostgresContainerFixture _postgres;

    public SubmitTests(ValidationHostFixture host, PostgresContainerFixture postgres)
    {
        _host = host;
        _postgres = postgres;
        host.Tooling.ResetValidate();
        host.Clock.Tick();
    }

    private PlaybookApi Api => _host.Api;

    private Guid[] Groups => [_host.Web, _host.Database];

    [Fact]
    public async Task Submit_with_passed_freezes_the_validated_yaml_and_moves_the_draft_to_in_review()
    {
        var (playbookId, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        var validated = await Api.ValidateOkAsync(versionId);
        var hash = validated.GetProperty("runs")[0].GetProperty("yamlSha256").GetString();
        var before = (await Api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetDateTimeOffset();
        _host.Clock.Tick();

        using var response = await Api.SubmitAsync(versionId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var version = await PlaybookApi.ReadAsync(response);
        Assert.Equal("InReview", version.GetProperty("status").GetString());
        Assert.Equal(_host.Clock.GetUtcNow(), version.GetProperty("submittedAt").GetDateTimeOffset());
        Assert.Equal("Passed", ValidationApi.StatusOf(version));
        Assert.Equal(["Download"], PlaybookApi.Actions(version));

        // generated_yaml = the YAML the tools validated (hash), also as the trigger computes it.
        Assert.Equal(hash, await Db.ScalarAsync<string>(Api.ConnectionString, "SELECT apm_sha256_hex(generated_yaml) FROM playbook_versions WHERE id = @id", ("id", versionId)));
        Assert.Equal(_host.Tooling.LastValidatedYaml, await Db.ScalarAsync<string>(Api.ConnectionString, "SELECT generated_yaml FROM playbook_versions WHERE id = @id", ("id", versionId)));
        using (var download = await Api.SendAsync("reviewer", HttpMethod.Get, $"/api/v1/versions/{versionId}/yaml"))
        {
            Assert.Equal(hash, download.Headers.GetValues("X-Content-Sha256").Single());
        }

        Assert.Equal(hash, await Db.ScalarAsync<string>(
            Api.ConnectionString,
            "SELECT details->>'yamlSha256' FROM audit_events WHERE version_id = @id AND action = 'version.submitted'",
            ("id", versionId)));
        Assert.True((await Api.GetPlaybookAsync(playbookId)).GetProperty("updatedAt").GetDateTimeOffset() > before);

        // A second submit: the version is no longer a Draft.
        using var again = await Api.SubmitAsync(versionId);
        await Problem.AssertAsync(again, 409, "version_not_draft");
    }

    [Fact]
    public async Task Submit_needs_passed_for_the_current_yaml()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);

        // NotRun
        using (var r = await Api.SubmitAsync(versionId))
        {
            await Problem.AssertAsync(r, 409, "validation_required");
        }

        // Failed (no-changed-when)
        _host.Tooling.ValidateResponder = yaml => StubToolingHandler.LintFailing(
            StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "ansible.builtin.command:"), "no-changed-when", "Commands should not change things"));
        await Api.ValidateOkAsync(versionId);
        using (var r = await Api.SubmitAsync(versionId))
        {
            await Problem.AssertAsync(r, 409, "validation_required");
        }

        // Passed, then changed → Outdated
        _host.Clock.Tick();
        _host.Tooling.ResetValidate();
        await Api.ValidateOkAsync(versionId);
        var version = await Api.GetVersionAsync(versionId);
        await Api.SaveOkAsync(versionId, ValidationApi.GoldenBody(PlaybookApi.RowVersionOf(version), Groups, ValidationApi.GoldenTasks("latest")));
        using (var r = await Api.SubmitAsync(versionId))
        {
            await Problem.AssertAsync(r, 409, "validation_required");
        }

        Assert.Equal("Draft", (await Api.GetVersionAsync(versionId)).GetProperty("status").GetString());
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.submitted"));
    }

    [Fact]
    public async Task Lint_warning_does_not_block_submit()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateResponder = yaml => StubToolingHandler.Result(
            StubToolingHandler.Run(true, 0),
            StubToolingHandler.Run(true, 0, StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "Start nginx"), "name[casing]", "All names should start with an uppercase letter.", "warning")));
        await Api.ValidateOkAsync(versionId);

        using var response = await Api.SubmitAsync(versionId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Submit_without_tasks_is_400_tasks()
    {
        var playbook = await Api.CreatePlaybookAsync(Groups);

        using var response = await Api.SubmitAsync(PlaybookApi.VersionIdOf(playbook));

        var problem = await Problem.AssertAsync(response, 400, "validation_failed");
        Assert.Equal(["tasks"], problem.GetProperty("errors").EnumerateObject().Select(e => e.Name));
    }

    [Fact]
    public async Task Listed_submit_can_still_end_in_400_when_a_module_was_disabled_after_the_validation()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        await Api.ValidateOkAsync(versionId);
        using (var disable = await Api.SendAsync("admin", HttpMethod.Patch, "/api/v1/modules/ansible.builtin.service", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        }

        try
        {
            // allowedActions does not run level 1 (api.md §5): the YAML and therefore Passed are unchanged.
            Assert.Contains("Submit", PlaybookApi.Actions(await Api.GetVersionAsync(versionId)));

            using var response = await Api.SubmitAsync(versionId);
            var problem = await Problem.AssertAsync(response, 400, "validation_failed");
            Assert.Equal(["tasks[3].moduleFqcn"], problem.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        }
        finally
        {
            using var enable = await Api.SendAsync("admin", HttpMethod.Patch, "/api/v1/modules/ansible.builtin.service", new { isEnabled = true });
            Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        }
    }

    [Fact]
    public async Task Archived_target_group_wins_over_validation_required()
    {
        var keep = await Api.CreateGroupAsync();
        var archived = await Api.CreateGroupAsync();

        // Passed, then the group is archived: Submit disappears from allowedActions, submit → host_group_archived.
        var (_, passed) = await Api.CreateGoldenDraftAsync([keep, archived]);
        await Api.ValidateOkAsync(passed);

        // Never validated: both rules apply, host_group_archived wins (api.md §3 step 7).
        var (_, notValidated) = await Api.CreateGoldenDraftAsync([keep, archived]);
        await Api.ArchiveGroupAsync(archived);

        var version = await Api.GetVersionAsync(passed);
        Assert.Equal("Passed", ValidationApi.StatusOf(version));
        Assert.DoesNotContain("Submit", PlaybookApi.Actions(version));
        using (var r = await Api.SubmitAsync(passed))
        {
            await Problem.AssertAsync(r, 409, "host_group_archived");
        }

        using (var r = await Api.SubmitAsync(notValidated))
        {
            await Problem.AssertAsync(r, 409, "host_group_archived");
        }
    }

    /// <summary>
    /// B4b review finding 2: a target group archived while submit runs. The test plays archiveHostGroup (row lock
    /// <c>FOR UPDATE</c>, archive, commit later). Submit must wait for that row before its archived check, so it sees the
    /// committed archive → 409 <c>host_group_archived</c>; without the lock it would read the group as active and freeze an
    /// InReview version with an archived group (workflow.md §5). If submit never waits, <c>WaitForWaitersAsync</c> fails.
    /// </summary>
    [Fact]
    public async Task Group_archived_while_submit_runs_is_409_host_group_archived()
    {
        var group = await Api.CreateGroupAsync();
        var (_, versionId) = await Api.CreateGoldenDraftAsync([_host.Web, group]);
        await Api.ValidateOkAsync(versionId);

        await using var archive = await HeldLock.AcquireAsync(Api.ConnectionString, "SELECT 1 FROM host_groups WHERE id = @id FOR UPDATE", ("id", group));
        await archive.ExecuteAsync("UPDATE host_groups SET is_archived = true WHERE id = @id", ("id", group));

        var submit = Api.SubmitAsync(versionId);
        await archive.WaitForWaitersAsync(1);
        await archive.ReleaseAsync();
        using var response = await submit;

        await Problem.AssertAsync(response, 409, "host_group_archived");
        Assert.Equal("Draft", await Db.ScalarAsync<string>(Api.ConnectionString, "SELECT status FROM playbook_versions WHERE id = @id", ("id", versionId)));
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.submitted"));
    }

    [Fact]
    public async Task Permission_and_state_errors()
    {
        var (playbookId, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        await Api.ValidateOkAsync(versionId);

        foreach (var user in new[] { "author2", "reviewer", "admin" })
        {
            using var r = await Api.SubmitAsync(versionId, user);
            await Problem.AssertAsync(r, 403, "forbidden");
        }

        using (var r = await Api.SubmitAsync(Guid.NewGuid()))
        {
            await Problem.AssertAsync(r, 404, "not_found");
        }

        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        using (var r = await Api.SubmitAsync(versionId))
        {
            await Problem.AssertAsync(r, 409, "playbook_archived");
        }
    }

    /// <summary>
    /// api.md §6.2: a newer failed lint run committed on a separate connection right before the submit UPDATE (after the
    /// handler saw Passed) – only the trigger <c>playbook_versions_guard</c> can reject it → 409 <c>validation_required</c>
    /// mapped by function and message, nothing stored, one warning.
    /// </summary>
    [Fact]
    public async Task Failed_run_committed_concurrently_before_the_submit_update_is_409_validation_required_from_the_trigger()
    {
        var connectionString = await _postgres.CreateDatabaseAsync();
        var interceptor = new InsertFailedLintRunBeforeSubmit(connectionString);
        await using var factory = new ApiFactory(
            connectionString,
            configureServices: services => services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor)));
        var api = new PlaybookApi(factory);
        await api.ImportModulesAsync();
        var group = await api.CreateGroupAsync("web");
        var (_, versionId) = await api.CreateGoldenDraftAsync([group]);
        await api.ValidateOkAsync(versionId);
        interceptor.Arm(versionId);

        using var response = await api.SubmitAsync(versionId);

        var problem = await Problem.AssertAsync(response, 409, "validation_required");
        Assert.Equal(1, interceptor.Fired);
        Assert.Equal("Draft", await Db.ScalarAsync<string>(connectionString, "SELECT status FROM playbook_versions WHERE id = @id", ("id", versionId)));
        Assert.Equal(0L, await api.AuditCountAsync(versionId, "version.submitted"));
        var warning = Assert.Single(
            factory.Logs.Entries,
            e => e.Category == "Apm.Api.Errors.ApiExceptionHandler" && e.Message.Contains("trg_playbook_versions_guard", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.DoesNotContain("trg_", problem.GetRawText(), StringComparison.Ordinal);
    }

    private sealed partial class InsertFailedLintRunBeforeSubmit(string connectionString) : DbCommandInterceptor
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
            await InsertIfDueAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await InsertIfDueAsync(command, cancellationToken);
            return result;
        }

        private async Task InsertIfDueAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (_version is not { } version || !UpdateVersion().IsMatch(command.CommandText) || Interlocked.Exchange(ref _fired, 1) == 1)
            {
                return;
            }

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO validation_runs (id, version_id, tool, success, yaml_sha256, created_by, created_at)
                SELECT gen_random_uuid(), v.id, 'ansible-lint', false, repeat('0', 64), v.created_by, now() + interval '1 day'
                FROM playbook_versions v WHERE v.id = @id
                """,
                connection);
            insert.Parameters.AddWithValue("id", version);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync(cancellationToken));
        }

        [GeneratedRegex("""UPDATE "?playbook_versions"?""", RegexOptions.IgnoreCase)]
        private static partial Regex UpdateVersion();
    }
}
