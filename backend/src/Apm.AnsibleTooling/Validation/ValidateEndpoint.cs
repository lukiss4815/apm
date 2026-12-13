using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.Processes;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// <c>POST /v1/validate</c> (ansible-integration.md §6, §7.1–7.2): syntax-check, then – only after a passing syntax-check –
/// ansible-lint, in a per-request work directory. Exit codes 0/4 (syntax-check) and 0/2 (lint) are results; anything else
/// is a tool failure (500). A timeout is 504 with the timed-out tool's <see cref="ToolResult"/> as ProblemDetails
/// extensions; no free validation slot within the wait is 503.
/// </summary>
public static partial class ValidateEndpoint
{
    /// <summary>Request body limit of <c>/v1/validate</c> (4 MB, §7.1): larger bodies are rejected with 413.</summary>
    public const long MaxRequestBodyBytes = 4 * 1024 * 1024;

    public static async Task<IResult> HandleAsync(
        ValidateRequest? request,
        IValidationToolRunner runner,
        ValidationGate gate,
        ValidationSettings settings,
        AnsibleVersions versions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(ValidateEndpoint));
        var errors = ValidateRequestValidator.Validate(request?.Yaml, request?.Groups);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors, title: "The request is invalid.");
        }

        using var slot = await gate.TryEnterAsync(cancellationToken);
        if (slot is null)
        {
            LogOverloaded(logger, gate.Wait.TotalSeconds);
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Too many validations are running; try again later.");
        }

        using var work = await WorkDirectory.CreateAsync(
            settings.WorkRoot, request!.Yaml!, request.Groups!, settings.AnsibleLintConfigPath, logger, cancellationToken);

        // Level 2: syntax-check.
        var syntax = await runner.SyntaxCheckAsync(work.Path, cancellationToken);
        if (syntax.TimedOut)
        {
            LogTimedOut(logger, ValidationToolRunner.SyntaxCheckExecutable, syntax.Duration.TotalMilliseconds);
            return Timeout("ansible-playbook --syntax-check timed out.", TimedOutResult(syntax));
        }

        if (syntax.ExitCode is not (0 or 4))
        {
            LogUnexpectedExitCode(logger, ValidationToolRunner.SyntaxCheckExecutable, syntax.ExitCode);
            LogToolOutput(logger, ValidationToolRunner.SyntaxCheckExecutable, OutputSanitizer.SanitizeAndTruncate(syntax.StandardOutput, work.Path));
            return ToolFailure("ansible-playbook --syntax-check failed.");
        }

        var syntaxOutput = OutputSanitizer.Sanitize(syntax.StandardOutput, work.Path);
        var syntaxResult = new ToolResult(
            syntax.ExitCode == 0,
            syntax.ExitCode,
            false,
            DurationMs(syntax),
            OutputSanitizer.Truncate(syntaxOutput, OutputSanitizer.MaxOutputBytes),
            SyntaxCheckOutputParser.Parse(syntaxOutput, failed: syntax.ExitCode != 0));

        if (syntax.ExitCode != 0)
        {
            return Results.Ok(new ValidateResponse(versions.AnsibleCore, versions.AnsibleLint, syntaxResult, null));
        }

        // Level 3: ansible-lint, only after a passing syntax-check.
        var lint = await runner.LintAsync(work.Path, cancellationToken);
        if (!string.IsNullOrWhiteSpace(lint.StandardError))
        {
            // Never stored or returned (#26): ansible-lint writes warnings, deprecations and tracebacks here even for clean files.
            LogLintStandardError(logger, lint.StandardError);
        }

        if (lint.TimedOut)
        {
            LogTimedOut(logger, ValidationToolRunner.LintExecutable, lint.Duration.TotalMilliseconds);
            return Timeout("ansible-lint timed out.", TimedOutResult(lint));
        }

        if (lint.OutputLimitExceeded)
        {
            LogOutputLimit(logger, ValidationToolRunner.LintExecutable, ValidationToolRunner.MaxLintStandardOutputBytes);
            return ToolFailure("ansible-lint output exceeded the size limit.");
        }

        if (lint.ExitCode is not (0 or 2))
        {
            LogUnexpectedExitCode(logger, ValidationToolRunner.LintExecutable, lint.ExitCode);
            LogToolOutput(logger, ValidationToolRunner.LintExecutable, OutputSanitizer.SanitizeAndTruncate(lint.StandardOutput, work.Path));
            return ToolFailure("ansible-lint failed.");
        }

        // SARIF from the complete stdout (never truncated); the returned output is sanitized first, then truncated.
        if (!SarifParser.TryParse(lint.StandardOutput, out var lintIssues))
        {
            LogUnparsable(logger, ValidationToolRunner.LintExecutable);
            return ToolFailure("ansible-lint returned output that could not be parsed.");
        }

        // A failed run always has an issue (like syntax-check): exit 2 without a SARIF result gets a fallback issue.
        var issues = lintIssues.Select(i => i with { Message = OutputSanitizer.Sanitize(i.Message, work.Path) }).ToList();
        if (lint.ExitCode != 0 && issues.Count == 0)
        {
            issues.Add(new ToolIssue(null, null, SarifParser.FallbackRule, SarifParser.FallbackMessage, "error"));
        }

        var lintResult = new ToolResult(
            lint.ExitCode == 0,
            lint.ExitCode,
            false,
            DurationMs(lint),
            OutputSanitizer.SanitizeAndTruncate(lint.StandardOutput, work.Path),
            issues);

        return Results.Ok(new ValidateResponse(versions.AnsibleCore, versions.AnsibleLint, syntaxResult, lintResult));
    }

    private static ToolResult TimedOutResult(ProcessResult result) =>
        new(false, result.ExitCode, true, DurationMs(result), string.Empty, []);

    private static long DurationMs(ProcessResult result) => (long)result.Duration.TotalMilliseconds;

    /// <summary>504 as ProblemDetails whose extensions are the <see cref="ToolResult"/> fields (§7.1).</summary>
    private static IResult Timeout(string title, ToolResult result) =>
        Results.Problem(
            statusCode: StatusCodes.Status504GatewayTimeout,
            title: title,
            extensions: new Dictionary<string, object?>
            {
                ["success"] = result.Success,
                ["exitCode"] = result.ExitCode,
                ["timedOut"] = result.TimedOut,
                ["durationMs"] = result.DurationMs,
                ["output"] = result.Output,
                ["issues"] = result.Issues,
            });

    private static IResult ToolFailure(string title) =>
        Results.Problem(statusCode: StatusCodes.Status500InternalServerError, title: title);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No validation slot became free within {WaitSeconds} s.")]
    private static partial void LogOverloaded(ILogger logger, double waitSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Tool} timed out after {DurationMs} ms and was killed.")]
    private static partial void LogTimedOut(ILogger logger, string tool, double durationMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Tool} exited with unexpected code {ExitCode}.")]
    private static partial void LogUnexpectedExitCode(ILogger logger, string tool, int exitCode);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Tool} output: {Output}")]
    private static partial void LogToolOutput(ILogger logger, string tool, string output);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Tool} stdout exceeded {LimitBytes} bytes.")]
    private static partial void LogOutputLimit(ILogger logger, string tool, int limitBytes);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Tool} output is not the expected SARIF document.")]
    private static partial void LogUnparsable(ILogger logger, string tool);

    [LoggerMessage(Level = LogLevel.Debug, Message = "ansible-lint stderr: {StandardError}")]
    private static partial void LogLintStandardError(ILogger logger, string standardError);
}
