using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IHostGroupRepository
{
    /// <summary>Read-only list ordered by name (byte order); archived groups only when <paramref name="includeArchived"/>.</summary>
    Task<IReadOnlyList<HostGroup>> ListAsync(bool includeArchived, CancellationToken cancellationToken);

    /// <summary>
    /// Loads a group (tracked) and locks its row (<c>SELECT … FOR UPDATE</c>) until the transaction ends, so concurrent
    /// updates and archives of the same group run one after the other. Requires an open transaction
    /// (<see cref="IUnitOfWork.BeginTransactionAsync"/>). <c>null</c> when it does not exist.
    /// </summary>
    Task<HostGroup?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Whether a group with this name exists (archived groups included).</summary>
    Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken);

    /// <summary>The subset of <paramref name="names"/> that already exists (archived groups included).</summary>
    Task<IReadOnlyList<string>> GetExistingNamesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken);

    /// <summary>Read-only groups with these ids (archived included), keyed by id; unknown ids are missing.</summary>
    Task<IReadOnlyDictionary<Guid, HostGroup>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="GetByIdsAsync"/>, but locks the rows <c>FOR SHARE</c> until the transaction ends and returns their
    /// committed state: an archive of one of them (<see cref="FindForUpdateAsync"/>) waits for this transaction, and one in
    /// progress is waited for and then seen. Used by submit for its archived-group check. Requires an open transaction.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, HostGroup>> GetByIdsForShareAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(HostGroup group);
}
