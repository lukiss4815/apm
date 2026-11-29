using System.Text.Json;
using System.Text.Json.Nodes;
using Apm.Domain;

namespace Apm.Application.Features.Modules.ImportModules;

/// <summary>
/// Checks <c>modules.json</c> before the tooling is called (ansible-integration.md §3.3 step 1): <c>ansibleCore</c> set,
/// <c>modules</c> not empty, valid and unique FQCNs, no option both basic and denied, and constraints shaped like the
/// contract's <c>ModuleConstraints</c>. Returns the first problem as a safe sentence, or the validated configuration.
/// </summary>
public static class ModuleCatalogConfigValidator
{
    /// <summary>Upper limit of one tooling <c>POST /v1/module-docs</c> request (ansible-integration.md §7.1).</summary>
    public const int MaxModules = 100;

    private static readonly string[] GroupListKeys = ["mutuallyExclusive", "requiredOneOf", "requiredTogether"];

    public static bool TryValidate(ModuleCatalogConfig config, out ValidModuleCatalogConfig? valid, out string? problem)
    {
        valid = null;
        problem = Validate(config, out var modules);
        if (problem is null)
        {
            valid = new ValidModuleCatalogConfig(config.AnsibleCore!, modules);
        }

        return problem is null;
    }

    private static string? Validate(ModuleCatalogConfig config, out List<ValidModuleConfig> modules)
    {
        modules = [];
        if (string.IsNullOrWhiteSpace(config.AnsibleCore))
        {
            return "'ansibleCore' is not set.";
        }

        if (config.Modules is null || config.Modules.Count == 0)
        {
            return "'modules' is empty.";
        }

        // The tooling accepts 1–100 FQCNs per request (ansible-integration.md §7.1); the API rejects more itself.
        if (config.Modules.Count > MaxModules)
        {
            return $"'modules' has {config.Modules.Count} entries; at most {MaxModules} are supported.";
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < config.Modules.Count; i++)
        {
            var entry = config.Modules[i];
            if (entry is null)
            {
                return $"Module entry {i + 1} is empty.";
            }

            if (!ModuleFqcn.IsValid(entry.Fqcn))
            {
                return $"Module entry {i + 1} has an invalid FQCN.";
            }

            var fqcn = entry.Fqcn!;
            if (!seen.Add(fqcn))
            {
                return $"Module '{fqcn}' is listed more than once.";
            }

            if (!TryOptionList(entry.BasicOptions, out var basic) || !TryOptionList(entry.DeniedOptions, out var denied))
            {
                return $"Module '{fqcn}' has an invalid basicOptions or deniedOptions list.";
            }

            var both = basic.Intersect(denied, StringComparer.Ordinal).FirstOrDefault();
            if (both is not null)
            {
                return $"Module '{fqcn}': option '{both}' is both basic and denied.";
            }

            if (basic.Distinct(StringComparer.Ordinal).Count() != basic.Count || denied.Distinct(StringComparer.Ordinal).Count() != denied.Count)
            {
                return $"Module '{fqcn}' lists an option twice in basicOptions or deniedOptions.";
            }

            var constraints = entry.Constraints ?? [];
            var constraintProblem = CollectConstraintOptions(constraints, out var constraintOptions);
            if (constraintProblem is not null)
            {
                return $"Module '{fqcn}': {constraintProblem}";
            }

            modules.Add(new ValidModuleConfig(fqcn, basic, denied, (JsonObject)constraints.DeepClone(), constraintOptions));
        }

        return null;
    }

    private static bool TryOptionList(IReadOnlyList<string?>? source, out List<string> options)
    {
        options = [];
        foreach (var option in source ?? [])
        {
            if (string.IsNullOrWhiteSpace(option))
            {
                return false;
            }

            options.Add(option);
        }

        return true;
    }

    /// <summary>Validates the shape of <c>constraints</c> and collects every option name it references.</summary>
    internal static string? CollectConstraintOptions(JsonObject constraints, out List<string> options)
    {
        options = [];
        foreach (var (key, value) in constraints)
        {
            if (GroupListKeys.Contains(key, StringComparer.Ordinal))
            {
                if (value is not JsonArray groups || groups.Count == 0)
                {
                    return $"constraint '{key}' must be a non-empty list of option groups.";
                }

                foreach (var group in groups)
                {
                    if (!TryStringList(group, options))
                    {
                        return $"constraint '{key}' must contain non-empty lists of option names.";
                    }
                }
            }
            else if (key == "requiredIf")
            {
                if (value is not JsonArray rules || rules.Count == 0)
                {
                    return "constraint 'requiredIf' must be a non-empty list.";
                }

                foreach (var rule in rules)
                {
                    if (rule is not JsonObject r
                        || !TryString(r["option"], out var option)
                        || !r.ContainsKey("value")
                        || !TryStringList(r["requires"], options)
                        || r.Count != 3)
                    {
                        return "each 'requiredIf' rule must have exactly 'option', 'value' and a non-empty 'requires' list.";
                    }

                    options.Add(option);
                }
            }
            else if (key == "requiredBy")
            {
                if (value is not JsonObject map || map.Count == 0)
                {
                    return "constraint 'requiredBy' must be a non-empty object.";
                }

                foreach (var (option, required) in map)
                {
                    if (string.IsNullOrWhiteSpace(option) || !TryStringList(required, options))
                    {
                        return "constraint 'requiredBy' must map option names to non-empty lists of option names.";
                    }

                    options.Add(option);
                }
            }
            else
            {
                return $"unknown constraint '{key}'.";
            }
        }

        options = options.Distinct(StringComparer.Ordinal).ToList();
        return null;
    }

    private static bool TryStringList(JsonNode? node, List<string> into)
    {
        if (node is not JsonArray array || array.Count == 0)
        {
            return false;
        }

        foreach (var item in array)
        {
            if (!TryString(item, out var value))
            {
                return false;
            }

            into.Add(value);
        }

        return true;
    }

    private static bool TryString(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetValue<string>()))
        {
            value = v.GetValue<string>();
            return true;
        }

        return false;
    }
}
