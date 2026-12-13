namespace Apm.AnsibleTooling.Contracts;

/// <summary>
/// Request of the tooling service <c>POST /v1/validate</c> (ansible-integration.md §7.1): the generated playbook YAML
/// (≤ 1 048 576 UTF-8 bytes) and the target group names (written to the inventory as empty sections).
/// </summary>
public sealed record ValidateRequest(string? Yaml, IReadOnlyList<string>? Groups);

/// <summary>
/// Response of <c>POST /v1/validate</c>. <see cref="Lint"/> is <c>null</c> when syntax-check failed (exit 4): ansible-lint
/// runs only after a passing syntax-check (ansible-integration.md §6).
/// </summary>
public sealed record ValidateResponse(string AnsibleCore, string AnsibleLint, ToolResult SyntaxCheck, ToolResult? Lint);

/// <summary>
/// Result of one tool run. <see cref="Output"/> is sanitized (no work paths) and truncated to 256 KB (§7.2).
/// On a timeout the service answers 504 with a ProblemDetails body that carries these fields as extensions.
/// </summary>
public sealed record ToolResult(
    bool Success,
    int ExitCode,
    bool TimedOut,
    long DurationMs,
    string Output,
    IReadOnlyList<ToolIssue> Issues);

/// <summary>
/// One finding of a tool. <see cref="Rule"/> is the SARIF <c>ruleId</c>, or <c>"syntax-check"</c> for every syntax-check
/// issue; <see cref="Level"/> is the SARIF level (<c>error</c>, <c>warning</c>, <c>note</c>), <c>error</c> for syntax-check.
/// Line and column are 1-based positions in the playbook, <c>null</c> when the tool reported none.
/// </summary>
public sealed record ToolIssue(int? Line, int? Column, string Rule, string Message, string Level);
