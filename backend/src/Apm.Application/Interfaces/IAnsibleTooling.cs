using System.Text.Json.Nodes;

namespace Apm.Application.Interfaces;

/// <summary>
/// Client of the isolated Ansible tooling service (ansible-integration.md §7). Failures are thrown as
/// <see cref="Common.Exceptions.AppException"/> with <c>ansible_service_unavailable</c> or <c>ansible_service_timeout</c>.
/// </summary>
public interface IAnsibleTooling
{
    /// <summary><c>POST /v1/module-docs</c>: the <c>doc</c> object per module and the FQCNs ansible-doc did not know.</summary>
    Task<ModuleDocs> GetModuleDocsAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken);

    /// <summary>
    /// <c>POST /v1/validate</c> (ansible-integration.md §6–§7.1): syntax-check, then ansible-lint when syntax-check passed.
    /// Tool <b>findings</b> are data in the result; a tool failure, timeout or overload throws
    /// <c>ansible_service_unavailable</c> / <c>ansible_service_timeout</c>. The result is checked for consistency.
    /// </summary>
    Task<ToolValidation> ValidateAsync(string yaml, IReadOnlyList<string> groups, CancellationToken cancellationToken);
}

/// <summary>Result of <see cref="IAnsibleTooling.GetModuleDocsAsync"/>.</summary>
public sealed record ModuleDocs(string AnsibleCore, IReadOnlyDictionary<string, JsonObject> Docs, IReadOnlyList<string> Missing);

/// <summary>Result of <see cref="IAnsibleTooling.ValidateAsync"/>. <see cref="Lint"/> is <c>null</c> exactly when syntax-check failed.</summary>
public sealed record ToolValidation(string AnsibleCore, string AnsibleLint, ToolRunResult SyntaxCheck, ToolRunResult? Lint);

/// <summary>One tool run: sanitized output (≤ 256 KB) and its findings.</summary>
public sealed record ToolRunResult(bool Success, int DurationMs, string Output, IReadOnlyList<ToolFinding> Issues);

/// <summary>
/// One finding as the tool reported it: 1-based <see cref="Line"/>/<see cref="Column"/> in the playbook (or <c>null</c>),
/// <see cref="Rule"/> = SARIF ruleId or <c>syntax-check</c>, <see cref="Level"/> = SARIF level (<c>error</c>, <c>warning</c>, <c>note</c>).
/// </summary>
public sealed record ToolFinding(int? Line, int? Column, string Rule, string Message, string Level);
