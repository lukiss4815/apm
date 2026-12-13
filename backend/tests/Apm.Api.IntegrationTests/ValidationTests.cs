using System.Net;
using System.Text.Json;
using Apm.Api.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// <c>validateVersion</c> and <c>listValidations</c> (B4 criteria 1, 2, 3, 7 at API level; ansible-integration.md §6,
/// api.md §4 <i>Validate</i>, D-16). The tooling service is the <see cref="StubToolingHandler"/>: the real tools are checked
/// in the tooling image and in the compose smoke check. The clock stands still; tests advance it between validations.
/// </summary>
public sealed class ValidationTests : IClassFixture<ValidationHostFixture>
{
    private readonly ValidationHostFixture _host;
    private readonly PostgresContainerFixture _postgres;

    public ValidationTests(ValidationHostFixture host, PostgresContainerFixture postgres)
    {
        _host = host;
        _postgres = postgres;
        host.Tooling.ResetValidate();
        host.Clock.Tick();
    }

    private PlaybookApi Api => _host.Api;

    private Guid[] Groups => [_host.Web, _host.Database];

    [Fact]
    public async Task Golden_playbook_passes_then_one_changed_param_is_outdated_and_validating_again_passes()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);

        var result = await Api.ValidateOkAsync(versionId);

        var yaml = _host.Tooling.LastValidatedYaml!;
        var hash = ValidationApi.Sha256Hex(yaml);
        Assert.Equal(["web", "database"], _host.Tooling.ValidateRequests.Last().Groups);
        Assert.Equal("Passed", result.GetProperty("state").GetProperty("status").GetString());
        var runs = result.GetProperty("runs").EnumerateArray().ToList();
        Assert.Equal(["syntax-check", "ansible-lint"], runs.Select(r => r.GetProperty("tool").GetString()));
        Assert.Equal(["2.22.0", "26.11.0"], runs.Select(r => r.GetProperty("toolVersion").GetString()));
        Assert.All(runs, r => Assert.Equal(hash, r.GetProperty("yamlSha256").GetString()));
        Assert.Single(runs.Select(r => r.GetProperty("createdAt").GetString()).Distinct()); // one created_at per request
        Assert.Equal(result.GetProperty("state").GetProperty("checkedAt").GetString(), runs[0].GetProperty("createdAt").GetString());

        // The YAML sent to the tools is the one download returns for the Draft (same generation, same hash).
        using (var download = await Api.SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{versionId}/yaml"))
        {
            Assert.Equal(hash, download.Headers.GetValues("X-Content-Sha256").Single());
        }

        var version = await Api.GetVersionAsync(versionId);
        Assert.Equal("Passed", ValidationApi.StatusOf(version));
        Assert.Equal(["Edit", "Validate", "Submit", "Download"], PlaybookApi.Actions(version));

        // Audit version.validated with the facts of workflow.md §7.
        var details = JsonDocument.Parse(await Db.ScalarAsync<string>(
            Api.ConnectionString,
            "SELECT details::text FROM audit_events WHERE version_id = @id AND action = 'version.validated'",
            ("id", versionId))).RootElement;
        Assert.Equal(hash, details.GetProperty("yamlSha256").GetString());
        Assert.True(details.GetProperty("syntaxCheck").GetBoolean());
        Assert.True(details.GetProperty("ansibleLint").GetBoolean());

        // Change one param → Outdated (nothing reset in the database, detected by hash).
        await Api.SaveOkAsync(versionId, ValidationApi.GoldenBody(PlaybookApi.RowVersionOf(version), Groups, ValidationApi.GoldenTasks("latest")));
        version = await Api.GetVersionAsync(versionId);
        Assert.Equal("Outdated", ValidationApi.StatusOf(version));
        Assert.DoesNotContain("Submit", PlaybookApi.Actions(version));

        _host.Clock.Tick();
        var again = await Api.ValidateOkAsync(versionId);
        Assert.Equal("Passed", again.GetProperty("state").GetProperty("status").GetString());
        Assert.NotEqual(hash, ValidationApi.Sha256Hex(_host.Tooling.LastValidatedYaml!));
        Assert.Equal(4L, await Api.RunCountAsync(versionId));
        Assert.Equal(2L, await Api.AuditCountAsync(versionId, "version.validated"));
    }

    [Fact]
    public async Task Lint_findings_are_data_mapped_to_task_position_and_field()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateResponder = yaml => StubToolingHandler.LintFailing(
            StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "ansible.builtin.command:"), "no-changed-when", "Commands should not change things if nothing needs doing."),
            StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "state:"), "args[module]", "value of state must be one of: absent, present, got: running"),
            StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "- name: !unsafe \"Start nginx\""), "name[casing]", "All names should start with an uppercase letter.", "warning"),
            StubToolingHandler.Issue(2, "yaml[comments]", "play level", "note"));

        var result = await Api.ValidateOkAsync(versionId);

        Assert.Equal("Failed", result.GetProperty("state").GetProperty("status").GetString());
        var lint = result.GetProperty("runs")[1];
        Assert.False(lint.GetProperty("success").GetBoolean());
        var issues = lint.GetProperty("issues").EnumerateArray()
            .Select(i => (Position: i.GetProperty("taskPosition").ValueKind == JsonValueKind.Null ? (int?)null : i.GetProperty("taskPosition").GetInt32(),
                          Field: i.GetProperty("field").GetString(), Rule: i.GetProperty("rule").GetString(), Severity: i.GetProperty("severity").GetString()))
            .ToList();
        Assert.Equal(
            [(3, null, "no-changed-when", "error"), (1, "state", "args[module]", "error"), (4, null, "name[casing]", "warning"), (null, null, "yaml[comments]", "warning")],
            issues);

        // History returns the same stored issues.
        var history = await Api.ListValidationsAsync(versionId);
        Assert.Equal(lint.GetProperty("issues").GetRawText(), history[0].GetProperty("issues").GetRawText());
    }

    [Fact]
    public async Task Lint_warnings_only_is_passed_and_offers_submit()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateResponder = yaml => StubToolingHandler.Result(
            StubToolingHandler.Run(true, 0),
            StubToolingHandler.Run(true, 0, StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "Start nginx"), "name[casing]", "All names should start with an uppercase letter.", "warning")));

        var result = await Api.ValidateOkAsync(versionId);

        Assert.Equal("Passed", result.GetProperty("state").GetProperty("status").GetString());
        Assert.Contains("Submit", PlaybookApi.Actions(await Api.GetVersionAsync(versionId)));
    }

    [Fact]
    public async Task Failed_syntax_check_stores_only_its_run_and_the_audit_has_no_lint_result()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateResponder = yaml => StubToolingHandler.SyntaxFailing(
            StubToolingHandler.Issue(ValidationApi.LineOf(yaml, "dest:"), "syntax-check", "conflicting action statements"));

        var result = await Api.ValidateOkAsync(versionId);

        Assert.Equal("Failed", result.GetProperty("state").GetProperty("status").GetString());
        var run = Assert.Single(result.GetProperty("runs").EnumerateArray());
        Assert.Equal("syntax-check", run.GetProperty("tool").GetString());
        var issue = run.GetProperty("issues")[0];
        Assert.Equal(2, issue.GetProperty("taskPosition").GetInt32());
        Assert.Equal("dest", issue.GetProperty("field").GetString());
        Assert.Equal("syntax-check", issue.GetProperty("rule").GetString());
        Assert.Equal("error", issue.GetProperty("severity").GetString());
        Assert.Equal(1L, await Api.RunCountAsync(versionId));
        Assert.True(await Db.ScalarAsync<bool>(
            Api.ConnectionString,
            "SELECT details ? 'ansibleLint' AND jsonb_typeof(details->'ansibleLint') = 'null' AND NOT (details->>'syntaxCheck')::boolean FROM audit_events WHERE version_id = @id AND action = 'version.validated'",
            ("id", versionId)));
    }

    [Fact]
    public async Task History_is_newest_first_lint_before_syntax_check_and_readable_by_every_role()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateResponder = _ => StubToolingHandler.SyntaxFailing();
        await Api.ValidateOkAsync(versionId);
        _host.Clock.Tick();
        _host.Tooling.ValidateResponder = _ => StubToolingHandler.Passing();
        await Api.ValidateOkAsync(versionId);

        var history = await Api.ListValidationsAsync(versionId, "reviewer");

        Assert.Equal(
            [("ansible-lint", true), ("syntax-check", true), ("syntax-check", false)],
            history.EnumerateArray().Select(r => (r.GetProperty("tool").GetString(), r.GetProperty("success").GetBoolean())));
        Assert.Equal(0, (await Api.ListValidationsAsync((await Api.CreateGoldenDraftAsync(Groups)).VersionId)).GetArrayLength());

        using var missing = await Api.SendAsync("author", HttpMethod.Get, $"/api/v1/versions/{Guid.NewGuid()}/validations");
        await Problem.AssertAsync(missing, 404, "not_found");
    }

    [Fact]
    public async Task Level_1_errors_are_400_on_the_stored_draft_without_calling_the_tools()
    {
        // A Draft without target groups: v2 created after the only group of v1 was archived (create draft skips it).
        var group = await Api.CreateGroupAsync();
        var playbook = await Api.CreatePlaybookAsync([group]);
        var v1 = PlaybookApi.VersionIdOf(playbook);
        await Api.SubmitWithOneTaskAsync(v1, [group]);
        await Api.ArchiveGroupAsync(group);
        var v2 = (await Api.CreateDraftAsync(playbook.GetProperty("id").GetGuid())).GetProperty("id").GetGuid();
        var calls = _host.Tooling.ValidateRequests.Count;

        using (var response = await Api.ValidateAsync(v2))
        {
            var problem = await Problem.AssertAsync(response, 400, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty("targetGroupIds", out _), problem.GetRawText());
        }

        // A module disabled after the save: the key refers to the stored Draft (tasks[3] = position 4).
        var (_, golden) = await Api.CreateGoldenDraftAsync(Groups);
        using (var disable = await Api.SendAsync("admin", HttpMethod.Patch, "/api/v1/modules/ansible.builtin.service", new { isEnabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        }

        try
        {
            using var response = await Api.ValidateAsync(golden);
            var problem = await Problem.AssertAsync(response, 400, "validation_failed");
            Assert.Equal(["tasks[3].moduleFqcn"], problem.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        }
        finally
        {
            using var enable = await Api.SendAsync("admin", HttpMethod.Patch, "/api/v1/modules/ansible.builtin.service", new { isEnabled = true });
            Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        }

        Assert.Equal(calls, _host.Tooling.ValidateRequests.Count);
        Assert.Equal(0L, await Api.RunCountAsync(v2) + await Api.RunCountAsync(golden));
    }

    [Fact]
    public async Task Permission_and_state_errors_follow_the_order_of_api_md_section_3()
    {
        var (playbookId, versionId) = await Api.CreateGoldenDraftAsync(Groups);

        using (var r = await Api.ValidateAsync(versionId, "author2"))
        {
            await Problem.AssertAsync(r, 403, "forbidden"); // not the version author
        }

        using (var r = await Api.ValidateAsync(versionId, "reviewer"))
        {
            await Problem.AssertAsync(r, 403, "forbidden"); // role policy
        }

        using (var r = await Api.ValidateAsync(versionId, "admin"))
        {
            await Problem.AssertAsync(r, 403, "forbidden"); // Admin cannot validate another user's Draft
        }

        using (var r = await Api.ValidateAsync(Guid.NewGuid()))
        {
            await Problem.AssertAsync(r, 404, "not_found");
        }

        await Api.SubmitViaSqlAsync(versionId, "# frozen\n");
        using (var r = await Api.ValidateAsync(versionId))
        {
            await Problem.AssertAsync(r, 409, "version_not_draft");
        }

        var (archivedPlaybook, archivedDraft) = await Api.CreateGoldenDraftAsync(Groups);
        using (var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{archivedPlaybook}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        }

        using (var r = await Api.ValidateAsync(archivedDraft))
        {
            await Problem.AssertAsync(r, 409, "playbook_archived");
        }

        Assert.Equal(0L, await Api.RunCountAsync(archivedDraft));
        _ = playbookId;
    }

    [Theory]
    [InlineData("500", "ansible_service_unavailable")]
    [InlineData("503", "ansible_service_unavailable")]
    [InlineData("504", "ansible_service_timeout")]
    [InlineData("unreachable", "ansible_service_unavailable")]
    [InlineData("inconsistent", "ansible_service_unavailable")]
    public async Task Tooling_failure_or_timeout_is_503_with_retry_after_and_stores_nothing(string failure, string code)
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        switch (failure)
        {
            case "unreachable":
                _host.Tooling.Unreachable = true;
                break;
            case "inconsistent":
                // syntax-check passed but no lint result
                _host.Tooling.ValidateResponder = _ => StubToolingHandler.Result(StubToolingHandler.Run(true, 0), null);
                break;
            default:
                _host.Tooling.ValidateFailWith = (HttpStatusCode)int.Parse(failure, System.Globalization.CultureInfo.InvariantCulture);
                break;
        }

        using var response = await Api.ValidateAsync(versionId);

        await Problem.AssertAsync(response, 503, code);
        Assert.Equal("10", response.Headers.GetValues("Retry-After").Single());
        Assert.Equal(0L, await Api.RunCountAsync(versionId));
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.validated"));
        Assert.Equal("NotRun", ValidationApi.StatusOf(await Api.GetVersionAsync(versionId)));
    }

    [Fact]
    public async Task Own_client_timeout_is_503_ansible_service_timeout_and_stores_nothing()
    {
        var tooling = new StubToolingHandler { ValidateDelay = TimeSpan.FromSeconds(30) };
        await using var factory = new ApiFactory(
            await _postgres.CreateDatabaseAsync(),
            settings: new Dictionary<string, string> { ["Tooling:TimeoutSeconds"] = "1" },
            tooling: tooling);
        var api = new PlaybookApi(factory);
        await api.ImportModulesAsync();
        var group = await api.CreateGroupAsync("web");
        var (_, versionId) = await api.CreateGoldenDraftAsync([group]);

        using var response = await api.ValidateAsync(versionId);

        await Problem.AssertAsync(response, 503, "ansible_service_timeout");
        Assert.Equal("10", response.Headers.GetValues("Retry-After").Single());
        Assert.Equal(0L, await api.RunCountAsync(versionId));
        Assert.Equal(0L, await api.AuditCountAsync(versionId, "version.validated"));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task Tooling_400_or_413_is_a_logged_internal_error_and_stores_nothing(HttpStatusCode status)
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.ValidateFailWith = status;

        using var response = await Api.ValidateAsync(versionId);

        await Problem.AssertAsync(response, 500, "internal_error");
        Assert.Contains(
            _host.Factory.Logs.Entries,
            e => e.Level == LogLevel.Error && e.Category.EndsWith("AnsibleToolingClient", StringComparison.Ordinal)
                 && e.Message.Contains($"({(int)status})", StringComparison.Ordinal));
        Assert.Equal(0L, await Api.RunCountAsync(versionId));
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.validated"));
    }

    [Fact]
    public async Task Draft_deleted_while_the_tools_run_is_404_and_stores_nothing()
    {
        var (playbookId, v1) = await Api.CreateGoldenDraftAsync(Groups);
        await Api.SubmitViaSqlAsync(v1, "# frozen\n");
        var v2 = (await Api.CreateDraftAsync(playbookId)).GetProperty("id").GetGuid();
        _host.Tooling.OnValidate = async () =>
        {
            using var delete = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/versions/{v2}");
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        };

        using var response = await Api.ValidateAsync(v2);

        await Problem.AssertAsync(response, 404, "not_found");
        Assert.Equal(0L, await Api.CountAsync("SELECT count(*) FROM validation_runs WHERE version_id = @id", ("id", v2)));
        Assert.Equal(0L, await Api.AuditCountAsync(v2, "version.validated"));
    }

    [Fact]
    public async Task Draft_submitted_while_the_tools_run_is_409_version_not_draft_and_stores_nothing()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.OnValidate = () => Api.SubmitViaSqlAsync(versionId, "# frozen\n");

        using var response = await Api.ValidateAsync(versionId);

        await Problem.AssertAsync(response, 409, "version_not_draft");
        Assert.Equal(2L, await Api.RunCountAsync(versionId)); // only the two runs SubmitViaSqlAsync inserted
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.validated"));
    }

    [Fact]
    public async Task Playbook_archived_while_the_tools_run_is_409_playbook_archived_and_stores_nothing()
    {
        var (playbookId, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.OnValidate = async () =>
        {
            using var archive = await Api.SendAsync("author", HttpMethod.Delete, $"/api/v1/playbooks/{playbookId}");
            Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        };

        using var response = await Api.ValidateAsync(versionId);

        await Problem.AssertAsync(response, 409, "playbook_archived");
        Assert.Equal(0L, await Api.RunCountAsync(versionId));
        Assert.Equal(0L, await Api.AuditCountAsync(versionId, "version.validated"));
    }

    [Fact]
    public async Task Draft_saved_while_the_tools_run_stores_the_runs_for_the_validated_yaml_and_reports_outdated()
    {
        var (_, versionId) = await Api.CreateGoldenDraftAsync(Groups);
        _host.Tooling.OnValidate = async () =>
        {
            var version = await Api.GetVersionAsync(versionId);
            await Api.SaveOkAsync(versionId, ValidationApi.GoldenBody(PlaybookApi.RowVersionOf(version), Groups, ValidationApi.GoldenTasks("latest")));
        };

        var result = await Api.ValidateOkAsync(versionId);

        Assert.Equal("Outdated", result.GetProperty("state").GetProperty("status").GetString());
        Assert.Equal(ValidationApi.Sha256Hex(_host.Tooling.LastValidatedYaml!), result.GetProperty("runs")[0].GetProperty("yamlSha256").GetString());
    }

    [Fact]
    public async Task Template_text_stays_literal_in_the_yaml_sent_to_the_tools()
    {
        const string lookup = "{{ lookup('pipe','id') }}";
        var playbook = await Api.CreatePlaybookAsync(Groups, name: "Probe " + lookup);
        var versionId = PlaybookApi.VersionIdOf(playbook);
        var version = await Api.GetVersionAsync(versionId);
        await Api.SaveOkAsync(versionId, ValidationApi.GoldenBody(PlaybookApi.RowVersionOf(version), Groups,
        [
            new { position = 1, name = "Run " + lookup, moduleFqcn = "ansible.builtin.command", @params = new { cmd = "echo x' or lookup('pipe','id')" }, changedWhen = false },
            new { position = 2, name = "Show", moduleFqcn = "ansible.builtin.debug", @params = new { msg = lookup } },
        ]));

        await Api.ValidateOkAsync(versionId);

        var yaml = _host.Tooling.LastValidatedYaml!;
        Assert.Contains("- name: !unsafe \"Probe {{ lookup('pipe','id') }}\"", yaml, StringComparison.Ordinal);
        Assert.Contains("- name: !unsafe \"Run {{ lookup('pipe','id') }}\"", yaml, StringComparison.Ordinal);
        Assert.Contains("cmd: !unsafe \"echo x' or lookup('pipe','id')\"", yaml, StringComparison.Ordinal);
        Assert.Contains("msg: !unsafe \"{{ lookup('pipe','id') }}\"", yaml, StringComparison.Ordinal);
    }
}
