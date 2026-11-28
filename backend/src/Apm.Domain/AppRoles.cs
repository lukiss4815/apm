namespace Apm.Domain;

/// <summary>
/// Application roles (Keycloak realm roles, exact case). Keycloak is the source of truth; <c>users.roles</c> is a snapshot.
/// </summary>
public static class AppRoles
{
    public const string Author = "Author";
    public const string Reviewer = "Reviewer";
    public const string Admin = "Admin";

    /// <summary>All APM roles in canonical order.</summary>
    public static IReadOnlyList<string> All { get; } = [Author, Reviewer, Admin];

    public static bool IsKnown(string role) => All.Contains(role, StringComparer.Ordinal);

    /// <summary>Keeps only APM roles, removes duplicates and returns them in canonical order.</summary>
    public static string[] Normalize(IEnumerable<string> roles)
    {
        var set = roles.ToHashSet(StringComparer.Ordinal);
        return All.Where(set.Contains).ToArray();
    }
}
