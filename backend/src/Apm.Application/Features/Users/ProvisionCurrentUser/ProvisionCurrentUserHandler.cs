using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Users.ProvisionCurrentUser;

/// <summary>Validated identity and profile claims of the current token (already extracted by the API layer).</summary>
public sealed record ExternalIdentity(string Issuer, string Subject, string DisplayName, string? Email, IReadOnlyCollection<string> Roles);

/// <summary>The local user resolved for the current request.</summary>
public sealed record ProvisionedUser(Guid Id, string DisplayName, IReadOnlyList<string> Roles);

/// <summary>
/// Just-in-time provisioning (authentication.md §4.1): resolves the external identity <c>(issuer, subject)</c> to a local
/// user, creates user + identity on first use and synchronizes profile and role snapshot under the write rule of
/// <see cref="User.SyncFromToken"/>. Idempotent and safe under concurrent first requests.
/// </summary>
public sealed class ProvisionCurrentUserHandler(IUserRepository users, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public const string IdentityUniqueIndex = "user_identities_issuer_subject_uq";

    public async Task<ProvisionedUser> HandleAsync(ExternalIdentity identity, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var user = await users.FindByIdentityAsync(identity.Issuer, identity.Subject, cancellationToken);

        if (user is null)
        {
            var created = User.Create(identity.Issuer, identity.Subject, identity.DisplayName, identity.Email, identity.Roles, now);
            users.Add(created);
            try
            {
                // users + user_identities in one SaveChangesAsync = one transaction (no orphan user on failure).
                await unitOfWork.SaveChangesAsync(cancellationToken);
                return ToResult(created);
            }
            catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == IdentityUniqueIndex)
            {
                // A concurrent first request created the identity first: discard ours and use theirs.
                unitOfWork.ClearChanges();
                user = await users.FindByIdentityAsync(identity.Issuer, identity.Subject, cancellationToken)
                       ?? throw new InvalidOperationException("The identity created by a concurrent request could not be loaded.", ex);
            }
        }

        if (user.SyncFromToken(identity.DisplayName, identity.Email, identity.Roles, now))
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return ToResult(user);
    }

    private static ProvisionedUser ToResult(User user) => new(user.Id, user.DisplayName, user.Roles);
}
