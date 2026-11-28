namespace Apm.Domain.Entities;

/// <summary>External identity (validated token <c>iss</c> + <c>sub</c>) mapped to one local user. Never matched by email.</summary>
public class UserIdentity
{
    private UserIdentity()
    {
        Issuer = string.Empty;
        Subject = string.Empty;
    }

    internal UserIdentity(User user, string issuer, string subject, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(issuer))
        {
            throw new ArgumentException("Issuer must not be blank.", nameof(issuer));
        }

        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new ArgumentException("Subject must not be blank.", nameof(subject));
        }

        User = user;
        Issuer = issuer;
        Subject = subject;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public User? User { get; private set; }
    public string Issuer { get; private set; }
    public string Subject { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
