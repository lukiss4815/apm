using System.Text.RegularExpressions;

namespace Apm.Domain;

/// <summary>
/// Allow-lists of a structured task condition (ansible-integration.md §4.3, §5.4; CHECKs <c>playbook_tasks_when_*</c>).
/// <c>when</c> is the only user-derived YAML scalar emitted without <c>!unsafe</c>, so level 1 and the generator both use
/// these rules.
/// </summary>
public static class TaskConditionRules
{
    public const string ValuePattern = "^[A-Za-z0-9._-]{1,64}$";

    public static IReadOnlyList<string> Facts { get; } = ["os_family", "distribution", "distribution_major_version"];

    public static IReadOnlyList<string> Operators { get; } = ["==", "!="];

    private static readonly Regex ValueRegex = new(ValuePattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static bool IsValidFact(string? fact) => fact is not null && Facts.Contains(fact, StringComparer.Ordinal);

    public static bool IsValidOperator(string? op) => op is not null && Operators.Contains(op, StringComparer.Ordinal);

    /// <summary>A trailing newline is rejected explicitly: .NET <c>$</c> matches before it, PostgreSQL <c>~</c> does not.</summary>
    public static bool IsValidValue(string? value) => !string.IsNullOrEmpty(value) && value[^1] != '\n' && ValueRegex.IsMatch(value);

    public static bool IsValid(string? fact, string? op, string? value) => IsValidFact(fact) && IsValidOperator(op) && IsValidValue(value);
}
