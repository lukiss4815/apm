using System.Text;
using System.Text.RegularExpressions;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// Re-validates <c>POST /v1/validate</c> input (the service trusts no caller, ansible-integration.md §7.1). Runs before
/// a validation slot is taken and before any file or process is created.
/// </summary>
public static class ValidateRequestValidator
{
    /// <summary>The level-1 limit of the generated YAML (§4.3), in UTF-8 bytes.</summary>
    public const int MaxYamlBytes = 1_048_576;

    /// <summary>Group count of validate (level 1, §4.3: ≥ 1 for validate, ≤ 10), re-checked as defence in depth (§7.1).</summary>
    public const int MinGroups = 1;

    public const int MaxGroups = 10;

    /// <summary>Same regex as the CHECK <c>host_groups_name_format</c> of schema.sql (checked by a test).</summary>
    public const string GroupNamePattern = "^[a-z][a-z0-9_]{0,62}$";

    /// <summary>Names the same CHECK excludes: Ansible's implicit groups and host.</summary>
    public static readonly IReadOnlySet<string> ReservedGroupNames = new HashSet<string>(StringComparer.Ordinal) { "all", "ungrouped", "localhost" };

    private static readonly Regex GroupName = new(GroupNamePattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Returns validation errors keyed like the request body (<c>yaml</c>, <c>groups</c>, <c>groups[1]</c>); empty when valid.</summary>
    public static Dictionary<string, string[]> Validate(string? yaml, IReadOnlyList<string>? groups)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (string.IsNullOrEmpty(yaml))
        {
            errors["yaml"] = ["The playbook YAML is required."];
        }
        else if (!TryGetUtf8ByteCount(yaml, out var bytes))
        {
            errors["yaml"] = ["The playbook YAML is not valid Unicode."];
        }
        else if (bytes > MaxYamlBytes)
        {
            errors["yaml"] = [$"The playbook YAML must not exceed {MaxYamlBytes} bytes in UTF-8."];
        }

        if (groups is null || groups.Count < MinGroups || groups.Count > MaxGroups)
        {
            errors["groups"] = [$"Between {MinGroups} and {MaxGroups} target groups are required."];
        }
        else
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < groups.Count; i++)
            {
                if (!IsValidGroupName(groups[i]))
                {
                    errors[$"groups[{i}]"] = ["Value must be a host group name (lowercase letters, digits and underscores, starting with a letter)."];
                }
                else if (!seen.Add(groups[i]))
                {
                    errors[$"groups[{i}]"] = ["Duplicate group."];
                }
            }
        }

        return errors;
    }

    /// <summary>
    /// <c>$</c> in .NET also matches before a trailing newline; PostgreSQL's <c>~</c> does not, so a trailing newline is
    /// rejected explicitly.
    /// </summary>
    public static bool IsValidGroupName(string? value) =>
        !string.IsNullOrEmpty(value) && value[^1] != '\n' && GroupName.IsMatch(value) && !ReservedGroupNames.Contains(value);

    /// <summary>The byte count the playbook file will have; <c>false</c> for an unpaired surrogate (not valid Unicode).</summary>
    public static bool TryGetUtf8ByteCount(string text, out int bytes)
    {
        try
        {
            bytes = StrictUtf8.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            bytes = 0;
            return false;
        }
    }
}
