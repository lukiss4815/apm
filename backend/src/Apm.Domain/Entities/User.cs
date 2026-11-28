namespace Apm.Domain.Entities;

/// <summary>
/// Local APM user profile. The identity key lives in <see cref="UserIdentity"/> (issuer, subject); email is profile data only.
/// </summary>
public class User
{
    /// <summary>When nothing changed, profile and <see cref="LastSeenAt"/> are rewritten at most this often (authentication.md §4.1).</summary>
    public static readonly TimeSpan LastSeenRefreshInterval = TimeSpan.FromMinutes(5);

    private readonly List<UserIdentity> _identities = [];

    private User()
    {
        DisplayName = string.Empty;
        Roles = [];
    }

    public Guid Id { get; private set; }
    public string? Email { get; private set; }
    public string DisplayName { get; private set; }

    /// <summary>Snapshot of the APM realm roles of the validated token, canonical order.</summary>
    public string[] Roles { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? LastSeenAt { get; private set; }

    public IReadOnlyCollection<UserIdentity> Identities => _identities;

    /// <summary>Creates a user together with its first external identity (JIT provisioning).</summary>
    public static User Create(string issuer, string subject, string displayName, string? email, IEnumerable<string> roles, DateTimeOffset now)
    {
        var user = new User
        {
            DisplayName = RequireText(displayName, nameof(displayName)),
            Email = email,
            Roles = AppRoles.Normalize(roles),
            CreatedAt = now,
            LastSeenAt = now,
        };
        user._identities.Add(new UserIdentity(user, issuer, subject, now));
        return user;
    }

    /// <summary>
    /// Applies the profile and roles of a validated token. Writes display name, email, roles and last-seen time only when
    /// display name, email or roles (compared as a set) differ, or when <see cref="LastSeenAt"/> is missing or older than
    /// <see cref="LastSeenRefreshInterval"/>. Returns <c>true</c> when anything was changed.
    /// </summary>
    public bool SyncFromToken(string displayName, string? email, IEnumerable<string> roles, DateTimeOffset now)
    {
        displayName = RequireText(displayName, nameof(displayName));
        var normalizedRoles = AppRoles.Normalize(roles);

        var profileChanged = !string.Equals(DisplayName, displayName, StringComparison.Ordinal)
                             || !string.Equals(Email, email, StringComparison.Ordinal)
                             || !Roles.ToHashSet(StringComparer.Ordinal).SetEquals(normalizedRoles);
        var lastSeenStale = LastSeenAt is null || now - LastSeenAt.Value > LastSeenRefreshInterval;

        if (!profileChanged && !lastSeenStale)
        {
            return false;
        }

        DisplayName = displayName;
        Email = email;
        Roles = normalizedRoles;
        LastSeenAt = now;
        return true;
    }

    private static string RequireText(string value, string name)
        => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Value must not be blank.", name) : value;
}
