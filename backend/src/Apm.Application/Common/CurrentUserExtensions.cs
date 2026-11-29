using Apm.Application.Interfaces;

namespace Apm.Application.Common;

public static class CurrentUserExtensions
{
    /// <summary>Whether the role snapshot of the current request contains <paramref name="role"/> (exact case).</summary>
    public static bool HasRole(this ICurrentUser user, string role) => user.Roles.Contains(role, StringComparer.Ordinal);
}
