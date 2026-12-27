using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Apm.Domain;

namespace Apm.Api.Validation;

/// <summary>A query value that is one of the audit actions (exact match), or absent (api.md §7).</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class AuditActionAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is null || (value is string text && AuditActions.All.Contains(text, StringComparer.Ordinal));
}

/// <summary>
/// A query value that is an RFC 3339 date-time with <c>Z</c> or an offset, or absent (api.md §7). The default binder of
/// <see cref="DateTimeOffset"/> would also accept a date only or a value without an offset and guess the time zone.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed partial class Rfc3339DateTimeAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is null || (value is string text && TryParse(text, out _));

    /// <summary>The value of a parameter this attribute has accepted.</summary>
    public static DateTimeOffset? Parse(string? text) =>
        text is null ? null : TryParse(text, out var value) ? value : throw new FormatException("Not an RFC 3339 date-time.");

    private static bool TryParse(string text, out DateTimeOffset value)
    {
        value = default;
        return Rfc3339().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})\z")]
    private static partial Regex Rfc3339();
}
