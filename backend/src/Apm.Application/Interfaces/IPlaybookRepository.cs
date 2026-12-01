using Apm.Application.Features.Playbooks;
using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IPlaybookRepository
{
    void Add(Playbook playbook);

    /// <summary>Loads a playbook read-only, or <c>null</c>.</summary>
    Task<Playbook?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Loads a playbook (tracked) and locks its row (<c>SELECT … FOR UPDATE</c>) until the transaction ends, so operations
    /// that check the playbook's state run one after the other (database.md §6). Requires an open transaction.
    /// </summary>
    Task<Playbook?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Like <see cref="FindForUpdateAsync"/> for the playbook of a version; <c>null</c> when the version does not exist.</summary>
    Task<Playbook?> FindForUpdateByVersionAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>One page of <c>listPlaybooks</c> (filtered, sorted and paged in the database) and the total count.</summary>
    Task<(IReadOnlyList<Playbook> Items, int TotalCount)> ListPageAsync(PlaybookListQuery query, CancellationToken cancellationToken);
}
