using System.Text.Json;

namespace Apm.AnsibleTooling.Contracts;

/// <summary>Request of the tooling service <c>POST /v1/module-docs</c>: 1–100 distinct FQCNs (ansible-integration.md §7.1).</summary>
public sealed record ModuleDocsRequest(IReadOnlyList<string>? Modules);

/// <summary>
/// Response of <c>POST /v1/module-docs</c>. <see cref="Docs"/> holds only the <c>doc</c> object of each module (never
/// <c>examples</c>, <c>metadata</c> or <c>return</c>); <see cref="Missing"/> lists the requested FQCNs whose key was absent
/// from the ansible-doc output.
/// </summary>
public sealed record ModuleDocsResponse(string AnsibleCore, IReadOnlyDictionary<string, JsonElement> Docs, IReadOnlyList<string> Missing);
