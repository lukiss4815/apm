using System.Text.RegularExpressions;

namespace Apm.Domain;

/// <summary>Rules for a host group name: an Ansible inventory group name written 1:1 to <c>hosts:</c> (CHECK <c>host_groups_name_format</c>).</summary>
public static class HostGroupName
{
    public const string Pattern = "^[a-z][a-z0-9_]{0,62}$";

    /// <summary>Names with a special meaning in Ansible inventories.</summary>
    public static IReadOnlyList<string> Reserved { get; } = ["all", "ungrouped", "localhost"];

    private static readonly Regex Regex = new(Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Returns a short English error message, or <c>null</c> when the name is valid.</summary>
    public static string? Validate(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "The name is required.";
        }

        if (name[^1] == '\n' || !Regex.IsMatch(name))
        {
            return "The name must start with a lowercase letter and contain only lowercase letters, digits and '_' (at most 63 characters).";
        }

        return Reserved.Contains(name, StringComparer.Ordinal)
            ? $"The name '{name}' is reserved by Ansible."
            : null;
    }
}
