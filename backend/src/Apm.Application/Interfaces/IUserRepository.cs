using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IUserRepository
{
    /// <summary>Loads (tracked) the user mapped to the external identity <c>(issuer, subject)</c>, or <c>null</c>. Never matches by email.</summary>
    Task<User?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken);

    /// <summary>Loads a user read-only, or <c>null</c>.</summary>
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Display names of these users, keyed by id (for <c>UserRef</c>); unknown ids are missing.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>Adds a new user together with its identities; written by the next <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    void Add(User user);
}
