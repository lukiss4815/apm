using System.Text.Json.Nodes;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Modules;

/// <summary>Schema <c>ModuleSummary</c> of the contract.</summary>
public sealed record ModuleSummaryDto(string Fqcn, string ShortDescription, bool IsEnabled)
{
    public static ModuleSummaryDto From(ModuleDefinition module) => new(module.Fqcn, module.ShortDescription, module.IsEnabled);
}

/// <summary>Schema <c>ModuleDefinition</c> of the contract.</summary>
public sealed record ModuleDefinitionDto(
    string Fqcn,
    string ShortDescription,
    string AnsibleVersion,
    bool IsEnabled,
    IReadOnlyList<string> BasicOptions,
    IReadOnlyList<string> DeniedOptions,
    JsonObject Options,
    JsonObject Constraints)
{
    public static ModuleDefinitionDto From(ModuleDefinition module) => new(
        module.Fqcn,
        module.ShortDescription,
        module.AnsibleVersion,
        module.IsEnabled,
        module.BasicOptions,
        module.DeniedOptions,
        module.OptionsSchema,
        module.Constraints);
}

/// <summary>Schema <c>ModuleImportResult</c> of the contract.</summary>
public sealed record ModuleImportResultDto(int Imported, string AnsibleCore);
