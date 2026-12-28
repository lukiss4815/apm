namespace Apm.Application.Features.Playbooks.Validation;

/// <summary>
/// String checks of level 1 (ansible-integration.md §4.3). Lengths are Unicode code points – the unit of PostgreSQL
/// <c>length()</c> and JSON Schema <c>maxLength</c>; an unpaired surrogate is invalid Unicode that PostgreSQL cannot store.
/// Each method returns a short English sentence, or <c>null</c> when the text is valid.
/// </summary>
public static class TextRules
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxHostGroupDescriptionLength = 500;
    public const int MaxCommentLength = 2000;
    public const int MaxValueLength = 100_000;

    /// <summary>
    /// Playbook and task names: 1–200 code points, not blank after trimming spaces, single line – no control characters
    /// and no Unicode line/paragraph separator (U+2028/U+2029, line breaks for YAML; NEL U+0085 is a control character).
    /// </summary>
    public static string? CheckName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Trim(' ').Length == 0)
        {
            return "The name is required.";
        }

        return CheckUnicode(name)
            ?? (name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029')
                ? "The name must be a single line without control characters."
                : null)
            ?? (CodePoints(name) > MaxNameLength ? $"The name must be at most {MaxNameLength} characters." : null);
    }

    /// <summary>Playbook description: ≤ 2000 code points, no control characters except <c>\n</c>, <c>\r</c>, <c>\t</c>.</summary>
    public static string? CheckDescription(string? description) => CheckFreeText(description, "description", MaxDescriptionLength);

    /// <summary>Host group description (api.md §4): the rules of a playbook description, ≤ 500 code points.</summary>
    public static string? CheckHostGroupDescription(string? description) => CheckFreeText(description, "description", MaxHostGroupDescriptionLength);

    /// <summary>Review comment (api.md §4): the rules of a description. Whether it may be blank depends on the decision.</summary>
    public static string? CheckComment(string? comment) => CheckFreeText(comment, "comment", MaxCommentLength);

    /// <summary>A string value of a param (after <c>\r\n</c> → <c>\n</c>): no control characters except <c>\n</c>/<c>\t</c>, ≤ 100 000 code points.</summary>
    public static string? CheckValue(string value)
    {
        return CheckUnicode(value)
            ?? (value.Any(c => char.IsControl(c) && c is not ('\n' or '\t'))
                ? "Text must not contain control characters (only line breaks and tabs are allowed)."
                : null)
            ?? (CodePoints(value) > MaxValueLength ? $"Text must be at most {MaxValueLength} characters." : null);
    }

    /// <summary>Number of Unicode code points (a surrogate pair counts once).</summary>
    public static int CodePoints(string text)
    {
        var count = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
            }

            count++;
        }

        return count;
    }

    /// <summary>Optional multi-line text; <paramref name="field"/> names it in the message.</summary>
    private static string? CheckFreeText(string? text, string field, int maxLength)
    {
        if (text is null)
        {
            return null;
        }

        return CheckUnicode(text)
            ?? (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))
                ? $"The {field} must not contain control characters."
                : null)
            ?? (CodePoints(text) > maxLength ? $"The {field} must be at most {maxLength} characters." : null);
    }

    private static string? CheckUnicode(string text) =>
        HasUnpairedSurrogate(text) ? "Text contains invalid Unicode (an unpaired surrogate)." : null;

    private static bool HasUnpairedSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return true;
                }

                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return true;
            }
        }

        return false;
    }
}
