using System.Text;
using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.Processes;
using Apm.AnsibleTooling.Validation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// <c>POST /v1/validate</c> logic with a fake tool runner (no Ansible needed; runs on the host and in CI): order of the
/// tools, exit-code interpretation, 500/503/504, the work directory and the output rules (ansible-integration.md §6, §7).
/// </summary>
public sealed class ValidateEndpointTests : IDisposable
{
    private const string Yaml = "---\n- name: !unsafe \"Zażółć\"\n  hosts: web:database\n";
    private const string LintConfig = "---\noffline: true\n";
    private const string EmptySarif = """{"runs": [{"results": []}]}""";

    private static readonly AnsibleVersions Versions = new("2.22.0", "26.11.0");

    // Forward slashes also on Windows (host tests): the fake outputs embed the path in JSON, as the real tools do on Linux.
    private readonly string _root = Path.Combine(Path.GetTempPath(), "apm-validate-tests-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
    private readonly ValidationSettings _settings;

    public ValidateEndpointTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "work"));
        var lintConfig = Path.Combine(_root, "ansible-lint.yml");
        File.WriteAllText(lintConfig, LintConfig);
        _settings = new ValidationSettings(Path.Combine(_root, "work"), 2, lintConfig);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(null, new[] { "web" })]
    [InlineData(Yaml, null)]
    [InlineData(Yaml, new[] { "all" })]
    public async Task Invalid_request_is_400_and_creates_nothing(string? yaml, string[]? groups)
    {
        var runner = new FakeRunner(Ok(""), Ok(EmptySarif));

        var result = await Handle(new ValidateRequest(yaml, groups), runner);

        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(result));
        Assert.Equal(0, runner.SyntaxCheckCalls + runner.LintCalls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    [Fact]
    public async Task Request_without_body_is_400() =>
        Assert.Equal(StatusCodes.Status400BadRequest, StatusCode(await Handle(null, new FakeRunner(Ok(""), Ok(EmptySarif)))));

    [Fact]
    public async Task The_work_directory_holds_the_three_files_while_the_tools_run_and_is_deleted_afterwards()
    {
        string? seenDirectory = null;
        var runner = new FakeRunner(Ok(""), Ok(EmptySarif))
        {
            OnSyntaxCheck = dir =>
            {
                seenDirectory = dir;
                Assert.Equal(Path.Combine(_settings.WorkRoot, Path.GetFileName(dir)), dir);
                Assert.True(Guid.TryParse(Path.GetFileName(dir), out _));
                Assert.Equal(Encoding.UTF8.GetBytes(Yaml), File.ReadAllBytes(Path.Combine(dir, "playbook.yml")));
                Assert.Equal("[web]\n[database]\n", File.ReadAllText(Path.Combine(dir, "inventory.ini")));
                Assert.Equal(LintConfig, File.ReadAllText(Path.Combine(dir, ".ansible-lint")));
                Assert.Equal(
                    [".ansible-lint", "inventory.ini", "playbook.yml"],
                    Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal));

                // Something a tool might leave behind (ansible-lint writes caches next to the playbook).
                Directory.CreateDirectory(Path.Combine(dir, ".cache", "x"));
            },
        };

        var result = await Handle(new ValidateRequest(Yaml, ["web", "database"]), runner);

        Assert.Equal(StatusCodes.Status200OK, StatusCode(result));
        Assert.NotNull(seenDirectory);
        Assert.False(Directory.Exists(seenDirectory));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    /// <summary>#32: both tools of a request share <c>&lt;work&gt;/home</c>; whatever the outcome, it is deleted with the request.</summary>
    [Theory]
    [InlineData(0, 0, false, 200)]
    [InlineData(0, 2, false, 200)]
    [InlineData(4, 0, false, 200)]
    [InlineData(1, 0, false, 500)]
    [InlineData(0, 1, false, 500)]
    [InlineData(0, -1, true, 504)]
    public async Task The_home_of_the_request_exists_while_the_tools_run_and_is_deleted_afterwards(int syntaxExit, int lintExit, bool lintTimesOut, int status)
    {
        var homes = new List<string>();
        ProcessResult UseHome(string dir, ProcessResult result)
        {
            var home = WorkDirectory.HomeOf(dir);
            Assert.Equal(Path.Combine(dir, "home"), home);
            Assert.True(Directory.Exists(home));
            Directory.CreateDirectory(Path.Combine(home, ".ansible", "plugins"));
            File.WriteAllText(Path.Combine(home, ".ansible", "plugins", "left-behind.py"), "x");
            homes.Add(home);
            return result;
        }

        var runner = new FakeRunner(
            dir => UseHome(dir, Ok("", syntaxExit)),
            dir => UseHome(dir, Ok(EmptySarif, lintExit) with { TimedOut = lintTimesOut }));

        var result = await Handle(new ValidateRequest(Yaml, ["web"]), runner);

        Assert.Equal(status, StatusCode(result));
        Assert.Equal(syntaxExit == 0 ? 2 : 1, homes.Count);
        Assert.Single(homes.Distinct());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    [Fact]
    public async Task Both_tools_pass_200_with_both_results()
    {
        var runner = new FakeRunner(Ok("[WARNING]: provided hosts list is empty\n\nplaybook: playbook.yml\n"), Ok(EmptySarif));

        var body = OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), runner));

        Assert.Equal(("2.22.0", "26.11.0"), (body.AnsibleCore, body.AnsibleLint));
        Assert.Equal((true, 0, false), (body.SyntaxCheck.Success, body.SyntaxCheck.ExitCode, body.SyntaxCheck.TimedOut));
        Assert.Empty(body.SyntaxCheck.Issues);
        Assert.NotNull(body.Lint);
        Assert.Equal((true, 0, false, EmptySarif), (body.Lint.Success, body.Lint.ExitCode, body.Lint.TimedOut, body.Lint.Output));
        Assert.Empty(body.Lint.Issues);
        Assert.Equal((1, 1), (runner.SyntaxCheckCalls, runner.LintCalls));
    }

    [Fact]
    public async Task Syntax_check_exit_4_is_a_failed_result_and_lint_does_not_run()
    {
        var runner = new FakeRunner(dir => Ok("[ERROR]: bad\nOrigin: " + dir + "/playbook.yml:5:3\n", 4), _ => Ok(EmptySarif));

        var body = OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), runner));

        Assert.Equal((false, 4), (body.SyntaxCheck.Success, body.SyntaxCheck.ExitCode));
        Assert.Null(body.Lint);
        Assert.Equal(0, runner.LintCalls);
        Assert.Equal("[ERROR]: bad\nOrigin: playbook.yml:5:3\n", body.SyntaxCheck.Output);
        var issue = Assert.Single(body.SyntaxCheck.Issues);
        Assert.Equal((5, 3, "syntax-check", "bad", "error"), (issue.Line, issue.Column, issue.Rule, issue.Message, issue.Level));
    }

    [Fact]
    public async Task Lint_exit_2_is_a_failed_result_with_its_issues_and_sanitized_output()
    {
        // The fake SARIF embeds the work path in JSON, as ansible-lint does on Linux; a Windows temp path ends in "\<guid>",
        // an invalid JSON escape. Runs in the CI backend job (Linux) and in the tooling image.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux work paths only (runs in CI and in the tooling image).");
        static string Sarif(string dir) =>
            """{"runs": [{"results": [{"ruleId": "no-changed-when", "level": "error", "message": {"text": "in DIR/playbook.yml"}, "locations": [{"physicalLocation": {"artifactLocation": {"uri": "playbook.yml", "uriBaseId": "SRCROOT"}, "region": {"startLine": 9}}}]}], "originalUriBaseIds": {"SRCROOT": {"uri": "file://DIR/"}}}]}"""
                .Replace("DIR", dir, StringComparison.Ordinal);
        var runner = new FakeRunner(_ => Ok(""), dir => Ok(Sarif(dir), 2));

        var body = OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), runner));

        Assert.NotNull(body.Lint);
        Assert.Equal((false, 2), (body.Lint.Success, body.Lint.ExitCode));
        var issue = Assert.Single(body.Lint.Issues);
        Assert.Equal((9, "no-changed-when", "in playbook.yml", "error"), (issue.Line, issue.Rule, issue.Message, issue.Level));
        Assert.DoesNotContain(_settings.WorkRoot, body.Lint.Output, StringComparison.Ordinal);
        Assert.Contains("\"uri\": \"\"", body.Lint.Output, StringComparison.Ordinal);
    }

    // Finding 4: a failed lint run always has at least one issue, like a failed syntax-check run.
    [Fact]
    public async Task Lint_exit_2_without_sarif_results_still_has_one_issue()
    {
        var body = OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok(""), Ok(EmptySarif, 2))));

        Assert.NotNull(body.Lint);
        Assert.False(body.Lint.Success);
        var issue = Assert.Single(body.Lint.Issues);
        Assert.Equal((null, null, "ansible-lint", "error"), (issue.Line, issue.Column, issue.Rule, issue.Level));
        Assert.Equal("ansible-lint reported a failure without a finding; see the output.", issue.Message);
    }

    [Fact]
    public async Task Lint_exit_0_without_results_has_no_issues() =>
        Assert.Empty(OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok(""), Ok(EmptySarif)))).Lint!.Issues);

    [Fact]
    public async Task Lint_stderr_is_never_returned_and_logged_only_at_debug()
    {
        const string noise = "ERROR    Error trying to append skipped rules\nTraceback (most recent call last):\nRuntimeError: Error in matching skip comment to a task";
        var logger = new CapturingLoggerFactory();
        var runner = new FakeRunner(Ok(""), new ProcessResult(0, EmptySarif, noise, false, false, TimeSpan.FromSeconds(2)));

        var body = OkBody(await ValidateEndpoint.HandleAsync(
            new ValidateRequest(Yaml, ["web"]), runner, Gate(), _settings, Versions, logger, TestContext.Current.CancellationToken));

        Assert.NotNull(body.Lint);
        Assert.True(body.Lint.Success);
        Assert.DoesNotContain("Traceback", body.Lint.Output, StringComparison.Ordinal);
        var entry = Assert.Single(logger.Entries, e => e.Message.Contains("Traceback", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Debug, entry.Level);
    }

    [Fact]
    public async Task Syntax_check_output_over_the_cap_is_truncated_not_a_failure()
    {
        var runner = new FakeRunner(new ProcessResult(0, new string('x', 300 * 1024), "", false, true, TimeSpan.Zero), Ok(EmptySarif));

        var body = OkBody(await Handle(new ValidateRequest(Yaml, ["web"]), runner));

        Assert.True(body.SyntaxCheck.Success);
        Assert.Equal(OutputSanitizer.MaxOutputBytes, body.SyntaxCheck.Output.Length);
    }

    public static TheoryData<int, int> UnexpectedExitCodes => new()
    {
        { 1, 0 }, { 2, 0 }, { 5, 0 }, { 250, 0 }, { -1, 0 },
        { 0, 1 }, { 0, 3 }, { 0, 4 }, { 0, 5 }, { 0, -1 },
    };

    [Theory]
    [MemberData(nameof(UnexpectedExitCodes))]
    public async Task Any_other_exit_code_is_a_tool_failure_500(int syntaxExit, int lintExit)
    {
        var runner = new FakeRunner(Ok("", syntaxExit), Ok(EmptySarif, lintExit));

        var result = await Handle(new ValidateRequest(Yaml, ["web"]), runner);

        Assert.Equal(StatusCodes.Status500InternalServerError, StatusCode(result));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("")]
    public async Task Unparsable_sarif_is_500(string stdout) =>
        Assert.Equal(
            StatusCodes.Status500InternalServerError,
            StatusCode(await Handle(new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok(""), Ok(stdout, 2)))));

    [Fact]
    public async Task Lint_stdout_over_the_cap_is_500_never_a_partial_parse() =>
        Assert.Equal(
            StatusCodes.Status500InternalServerError,
            StatusCode(await Handle(
                new ValidateRequest(Yaml, ["web"]),
                new FakeRunner(Ok(""), new ProcessResult(0, EmptySarif, "", false, true, TimeSpan.Zero)))));

    [Fact]
    public async Task Syntax_check_timeout_is_504_problem_with_the_tool_result()
    {
        var runner = new FakeRunner(TimedOut(), Ok(EmptySarif));

        var problem = Assert.IsType<ProblemHttpResult>(await Handle(new ValidateRequest(Yaml, ["web"]), runner));

        AssertTimedOutProblem(problem);
        Assert.Equal(0, runner.LintCalls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    [Fact]
    public async Task Lint_timeout_is_504_problem_with_the_tool_result()
    {
        var problem = Assert.IsType<ProblemHttpResult>(await Handle(new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok(""), TimedOut())));

        AssertTimedOutProblem(problem);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_settings.WorkRoot));
    }

    [Fact]
    public async Task Without_a_free_slot_within_the_wait_the_request_is_503_and_starts_nothing()
    {
        using var gate = new ValidationGate(2, TimeSpan.FromMilliseconds(200));
        var release = new TaskCompletionSource();
        var blocking = new FakeRunner(Ok(""), Ok(EmptySarif)) { Block = release.Task };
        var ct = TestContext.Current.CancellationToken;

        var first = ValidateEndpoint.HandleAsync(new ValidateRequest(Yaml, ["web"]), blocking, gate, _settings, Versions, NullLoggerFactory.Instance, ct);
        var second = ValidateEndpoint.HandleAsync(new ValidateRequest(Yaml, ["web"]), blocking, gate, _settings, Versions, NullLoggerFactory.Instance, ct);
        await blocking.WaitForStartsAsync(2);

        var third = new FakeRunner(Ok(""), Ok(EmptySarif));
        var result = await ValidateEndpoint.HandleAsync(new ValidateRequest(Yaml, ["web"]), third, gate, _settings, Versions, NullLoggerFactory.Instance, ct);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, StatusCode(result));
        Assert.Equal(0, third.SyntaxCheckCalls);

        release.SetResult();
        Assert.Equal(StatusCodes.Status200OK, StatusCode(await first));
        Assert.Equal(StatusCodes.Status200OK, StatusCode(await second));

        // The slots are free again.
        Assert.Equal(StatusCodes.Status200OK, StatusCode(await ValidateEndpoint.HandleAsync(
            new ValidateRequest(Yaml, ["web"]), third, gate, _settings, Versions, NullLoggerFactory.Instance, ct)));
    }

    [Fact]
    public async Task A_tool_failure_releases_the_slot()
    {
        using var gate = new ValidationGate(1, TimeSpan.FromMilliseconds(100));
        var ct = TestContext.Current.CancellationToken;

        var failed = await ValidateEndpoint.HandleAsync(
            new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok("", 1), Ok(EmptySarif)), gate, _settings, Versions, NullLoggerFactory.Instance, ct);
        var next = await ValidateEndpoint.HandleAsync(
            new ValidateRequest(Yaml, ["web"]), new FakeRunner(Ok(""), Ok(EmptySarif)), gate, _settings, Versions, NullLoggerFactory.Instance, ct);

        Assert.Equal(StatusCodes.Status500InternalServerError, StatusCode(failed));
        Assert.Equal(StatusCodes.Status200OK, StatusCode(next));
    }

    private static void AssertTimedOutProblem(ProblemHttpResult problem)
    {
        Assert.Equal(StatusCodes.Status504GatewayTimeout, problem.StatusCode);
        Assert.Equal("application/problem+json", problem.ContentType);
        var extensions = problem.ProblemDetails.Extensions;
        Assert.Equal(["durationMs", "exitCode", "issues", "output", "success", "timedOut"], extensions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(true, extensions["timedOut"]);
        Assert.Equal(false, extensions["success"]);
        Assert.Equal(30_000L, extensions["durationMs"]);
        Assert.Equal(string.Empty, extensions["output"]);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<ToolIssue>>(extensions["issues"]));
    }

    private Task<IResult> Handle(ValidateRequest? request, FakeRunner runner) =>
        ValidateEndpoint.HandleAsync(request, runner, Gate(), _settings, Versions, NullLoggerFactory.Instance, TestContext.Current.CancellationToken);

    private static ValidationGate Gate() => new(2, TimeSpan.FromSeconds(1));

    private static int? StatusCode(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    private static ValidateResponse OkBody(IResult result) => Assert.IsType<Ok<ValidateResponse>>(result).Value!;

    private static ProcessResult Ok(string output, int exitCode = 0) => new(exitCode, output, string.Empty, false, false, TimeSpan.FromMilliseconds(1500));

    private static ProcessResult TimedOut() => new(-1, string.Empty, string.Empty, true, false, TimeSpan.FromSeconds(30));

    /// <summary>Counts calls, can inspect the work directory and can block until released.</summary>
    private sealed class FakeRunner(Func<string, ProcessResult> syntaxCheck, Func<string, ProcessResult> lint) : IValidationToolRunner
    {
        private readonly SemaphoreSlim _starts = new(0);

        public FakeRunner(ProcessResult syntaxCheck, ProcessResult lint)
            : this(_ => syntaxCheck, _ => lint)
        {
        }

        public int SyntaxCheckCalls { get; private set; }

        public int LintCalls { get; private set; }

        public Action<string>? OnSyntaxCheck { get; init; }

        public Task? Block { get; init; }

        public async Task WaitForStartsAsync(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Assert.True(await _starts.WaitAsync(TimeSpan.FromSeconds(10)), "the blocked validations did not start");
            }
        }

        public async Task<ProcessResult> SyntaxCheckAsync(string workDirectory, CancellationToken cancellationToken)
        {
            SyntaxCheckCalls++;
            OnSyntaxCheck?.Invoke(workDirectory);
            _starts.Release();
            if (Block is not null)
            {
                await Block.WaitAsync(cancellationToken);
            }

            return syntaxCheck(workDirectory);
        }

        public Task<ProcessResult> LintAsync(string workDirectory, CancellationToken cancellationToken)
        {
            LintCalls++;
            return Task.FromResult(lint(workDirectory));
        }
    }

    internal sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IReadOnlyList<(LogLevel Level, string Message)> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
