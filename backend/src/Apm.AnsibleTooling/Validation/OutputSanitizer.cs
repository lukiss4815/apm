using System.Text;

namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// Output rules of ansible-integration.md §7.2: absolute work paths are replaced so container paths never reach users,
/// always on the complete text and before truncating to 256 KB, so a cut can never leave half a path behind.
/// </summary>
public static class OutputSanitizer
{
    /// <summary>Limit of the stored/returned <c>output</c> of a tool run, in UTF-8 bytes.</summary>
    public const int MaxOutputBytes = 256 * 1024;

    /// <summary>
    /// Replaces, in this order: <c>[file://]&lt;workDir&gt;/playbook.yml</c> → <c>playbook.yml</c>; any other
    /// <c>[file://]&lt;workDir&gt;/</c> → nothing (a path relative to the work directory remains); a bare
    /// <c>[file://]&lt;workDir&gt;</c> → <c>.</c>.
    /// </summary>
    public static string Sanitize(string text, string workDirectory)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var dir = Path.TrimEndingDirectorySeparator(workDirectory);
        var playbook = dir + "/" + WorkDirectory.PlaybookFileName;
        return text
            .Replace("file://" + playbook, WorkDirectory.PlaybookFileName, StringComparison.Ordinal)
            .Replace(playbook, WorkDirectory.PlaybookFileName, StringComparison.Ordinal)
            .Replace("file://" + dir + "/", string.Empty, StringComparison.Ordinal)
            .Replace(dir + "/", string.Empty, StringComparison.Ordinal)
            .Replace("file://" + dir, ".", StringComparison.Ordinal)
            .Replace(dir, ".", StringComparison.Ordinal);
    }

    /// <summary>Sanitizes, then truncates to <see cref="MaxOutputBytes"/> UTF-8 bytes at a code-point boundary.</summary>
    public static string SanitizeAndTruncate(string text, string workDirectory) => Truncate(Sanitize(text, workDirectory), MaxOutputBytes);

    public static string Truncate(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes)
        {
            return text;
        }

        // Count code points so a surrogate pair is never split.
        var bytes = 0;
        var index = 0;
        while (index < text.Length)
        {
            var length = char.IsSurrogatePair(text, index) ? 2 : 1;
            var size = Encoding.UTF8.GetByteCount(text.AsSpan(index, length));
            if (bytes + size > maxBytes)
            {
                break;
            }

            bytes += size;
            index += length;
        }

        return text[..index];
    }
}
