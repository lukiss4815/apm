namespace Apm.AnsibleTooling.Contracts;

/// <summary>
/// Response of the tooling service <c>GET /health</c> (ansible-integration.md §7.1).
/// The versions are read once at startup from the installed Python distributions.
/// </summary>
public sealed record ToolingHealthResponse(string Status, string AnsibleCore, string AnsibleLint);
