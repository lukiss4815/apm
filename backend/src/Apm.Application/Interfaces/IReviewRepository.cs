using Apm.Application.Features.Reviews;
using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IReviewRepository
{
    /// <summary>Adds a review; saving it makes the database trigger set the version status (database.md §6).</summary>
    void Add(Review review);

    /// <summary>
    /// Versions InReview that <paramref name="userId"/> did not create, oldest submit first, ties by version id. The target
    /// groups are not filled (they are read in one batch by <see cref="IPlaybookVersionRepository.GetTargetGroupsAsync"/>).
    /// </summary>
    Task<IReadOnlyList<PendingReviewDto>> ListPendingAsync(Guid userId, CancellationToken cancellationToken);
}
