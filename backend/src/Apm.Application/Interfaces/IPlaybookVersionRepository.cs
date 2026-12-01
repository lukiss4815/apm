using Apm.Application.Features.Playbooks;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IPlaybookVersionRepository
{
    /// <summary>Adds a new version with its tasks and target groups.</summary>
    void Add(PlaybookVersion version);

    /// <summary>Deletes a Draft; its tasks, target groups and validation runs go with it (<c>ON DELETE CASCADE</c>).</summary>
    void Remove(PlaybookVersion version);

    /// <summary>
    /// Loads a version, or <c>null</c>. <paramref name="withContent"/> includes tasks and target groups;
    /// <paramref name="tracked"/> = for a change (inside the transaction that locked its playbook).
    /// </summary>
    Task<PlaybookVersion?> GetAsync(Guid id, bool withContent, bool tracked, CancellationToken cancellationToken);

    /// <summary>The version with the highest number, read-only with tasks and target groups.</summary>
    Task<PlaybookVersion?> GetLatestWithContentAsync(Guid playbookId, CancellationToken cancellationToken);

    /// <summary>Whether the playbook has a version in <paramref name="status"/>.</summary>
    Task<bool> ExistsWithStatusAsync(Guid playbookId, VersionStatus status, CancellationToken cancellationToken);

    /// <summary>Number, id and status of every version of these playbooks.</summary>
    Task<IReadOnlyList<VersionHead>> GetHeadsAsync(IReadOnlyCollection<Guid> playbookIds, CancellationToken cancellationToken);

    /// <summary>Target groups (id, name) of these versions in position order, keyed by version id.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<GroupRefDto>>> GetTargetGroupsAsync(
        IReadOnlyCollection<Guid> versionIds,
        CancellationToken cancellationToken);

    /// <summary><c>listVersions</c>: newest first.</summary>
    Task<IReadOnlyList<VersionSummaryDto>> ListSummariesAsync(Guid playbookId, CancellationToken cancellationToken);

    /// <summary>The review of a version, or <c>null</c>.</summary>
    Task<ReviewDto?> GetReviewAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>The latest <c>syntax-check</c> and <c>ansible-lint</c> run of a version (ansible-integration.md §6.5).</summary>
    Task<(LatestRun? SyntaxCheck, LatestRun? Lint)> GetLatestRunsAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>
    /// Tracks the child rows created by <see cref="PlaybookVersion.ReplaceContent"/> as new. Call it right after
    /// <c>ReplaceContent</c>, before anything else touches the context.
    /// </summary>
    void TrackAdded(VersionContentChanges changes);

    /// <summary>
    /// Prepares the version row of a save: <paramref name="expectedRowVersion"/> becomes the original concurrency token (a
    /// save committed in between fails with a concurrency conflict), and <c>updated_at</c> is always written so that
    /// <c>xmin</c> changes even when only tasks or groups changed (database.md §6).
    /// </summary>
    void MarkSaved(PlaybookVersion version, uint expectedRowVersion);
}
