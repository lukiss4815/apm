using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Apm.Application.Features.Playbooks;

/// <summary>File name of a YAML download (api.md §8): <c>&lt;slug&gt;-v&lt;n&gt;.yml</c> from the <b>current</b> playbook name.</summary>
public static class DownloadFileName
{
    public const int MaxSlugLength = 60;
    public const string FallbackSlug = "playbook";

    public static string For(string playbookName, int versionNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"{Slug(playbookName)}-v{versionNumber}.yml");

    /// <summary>
    /// Lowercase (invariant), every run of characters outside <c>[a-z0-9]</c> → <c>-</c>, trim <c>-</c>, truncate to 60,
    /// trim trailing <c>-</c> again; <c>playbook</c> when empty.
    /// </summary>
    public static string Slug(string name)
    {
        var lower = name.ToLowerInvariant();
        var builder = new StringBuilder(lower.Length);
        var pendingDash = false;
        foreach (var c in lower)
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (pendingDash && builder.Length > 0)
                {
                    builder.Append('-');
                }

                pendingDash = false;
                builder.Append(c);
            }
            else
            {
                // Leading runs are dropped (trim), inner runs become one '-', a trailing run is never written (trim).
                pendingDash = true;
            }
        }

        var slug = builder.ToString();
        if (slug.Length > MaxSlugLength)
        {
            slug = slug[..MaxSlugLength].TrimEnd('-');
        }

        return slug.Length == 0 ? FallbackSlug : slug;
    }

    /// <summary>Lowercase hex SHA-256 of <paramref name="bytes"/> (header <c>X-Content-Sha256</c>).</summary>
    public static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
