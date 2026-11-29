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
}

/// <summary>Result of <see cref="IAnsibleTooling.GetModuleDocsAsync"/>.</summary>
public sealed record ModuleDocs(string AnsibleCore, IReadOnlyDictionary<string, JsonObject> Docs, IReadOnlyList<string> Missing);
