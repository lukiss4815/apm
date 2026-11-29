using System.Text.RegularExpressions;

namespace Apm.AnsibleTooling.ModuleDocs;

/// <summary>
/// Re-validates <c>POST /v1/module-docs</c> input (the service trusts no caller, ansible-integration.md §7.1).
/// Runs before any process is started.
/// </summary>
public static class ModuleDocsRequestValidator
{
    /// <summary>Same regex as the CHECK <c>module_definitions_fqcn_format</c> of schema.sql (checked by a test).</summary>
    public const string FqcnPattern = @"^[a-z0-9_]+\.[a-z0-9_]+\.[a-z0-9_]+$";

    public const int MaxModules = 100;

    private static readonly Regex Fqcn = new(FqcnPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Returns validation errors keyed like the request body (<c>modules</c>, <c>modules[3]</c>); empty when valid.</summary>
    public static Dictionary<string, string[]> Validate(IReadOnlyList<string>? modules)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (modules is null || modules.Count == 0)
        {
            errors["modules"] = ["At least one module is required."];
            return errors;
        }

        if (modules.Count > MaxModules)
        {
            errors["modules"] = [$"At most {MaxModules} modules are allowed."];
            return errors;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < modules.Count; i++)
        {
            var fqcn = modules[i];
            if (!IsValidFqcn(fqcn))
            {
                errors[$"modules[{i}]"] = ["Value must be a fully qualified collection name (namespace.collection.module)."];
            }
            else if (!seen.Add(fqcn))
            {
                errors[$"modules[{i}]"] = ["Duplicate module."];
            }
        }

        return errors;
    }

    /// <summary>
    /// <c>$</c> in .NET also matches before a trailing newline; PostgreSQL's <c>~</c> does not, so a trailing newline is
    /// rejected explicitly.
    /// </summary>
    public static bool IsValidFqcn(string? value) =>
        !string.IsNullOrEmpty(value) && value[^1] != '\n' && Fqcn.IsMatch(value);
}
