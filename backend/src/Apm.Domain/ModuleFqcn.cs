using System.Text.RegularExpressions;

namespace Apm.Domain;

/// <summary>Fully qualified collection name of a module, e.g. <c>ansible.builtin.copy</c>.</summary>
public static class ModuleFqcn
{
    /// <summary>Same regex as the CHECK <c>module_definitions_fqcn_format</c> of schema.sql (checked by a test).</summary>
    public const string Pattern = @"^[a-z0-9_]+\.[a-z0-9_]+\.[a-z0-9_]+$";

    private static readonly Regex Regex = new(Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// <c>$</c> in .NET also matches before a trailing newline; PostgreSQL's <c>~</c> does not, so a trailing newline is
    /// rejected explicitly.
    /// </summary>
    public static bool IsValid(string? value) => !string.IsNullOrEmpty(value) && value[^1] != '\n' && Regex.IsMatch(value);
}
