using System.Text.Json.Nodes;

namespace Apm.Application.Features.Modules.ImportModules;

/// <summary>
/// <c>modules.json</c> as read from disk (ansible-integration.md §3.2). Properties are nullable because the file is input:
/// <see cref="ModuleCatalogConfigValidator"/> checks it before anything else happens.
/// </summary>
public sealed record ModuleCatalogConfig(string? AnsibleCore, IReadOnlyList<ModuleConfigEntry?>? Modules);

/// <summary>One module entry of <c>modules.json</c>.</summary>
public sealed record ModuleConfigEntry(
    string? Fqcn,
    IReadOnlyList<string?>? BasicOptions,
    IReadOnlyList<string?>? DeniedOptions,
    JsonObject? Constraints);

/// <summary>A configuration entry after validation (all values present).</summary>
public sealed record ValidModuleConfig(
    string Fqcn,
    IReadOnlyList<string> BasicOptions,
    IReadOnlyList<string> DeniedOptions,
    JsonObject Constraints,
    IReadOnlyList<string> ConstraintOptions);

/// <summary>The whole configuration after validation.</summary>
public sealed record ValidModuleCatalogConfig(string AnsibleCore, IReadOnlyList<ValidModuleConfig> Modules);
