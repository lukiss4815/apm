using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Reviews;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class ReviewRepository(AppDbContext db) : IReviewRepository
{
    public void Add(Review review) => db.Reviews.Add(review);

    public async Task<IReadOnlyList<PendingReviewDto>> ListPendingAsync(Guid userId, CancellationToken cancellationToken)
    {
        // submitted_at is never null for a submitted version (CHECK of playbook_versions).
        var rows = await (
                from version in db.PlaybookVersions.AsNoTracking()
                join playbook in db.Playbooks.AsNoTracking() on version.PlaybookId equals playbook.Id
                join author in db.Users.AsNoTracking() on version.CreatedBy equals author.Id
                where version.Status == VersionStatus.InReview && version.CreatedBy != userId
                orderby version.SubmittedAt, version.Id
                select new
                {
                    version.Id,
                    version.PlaybookId,
                    playbook.Name,
                    version.VersionNumber,
                    AuthorId = author.Id,
                    author.DisplayName,
                    version.SubmittedAt,
                })
            .ToListAsync(cancellationToken);

        return rows
            .Select(r => new PendingReviewDto(
                r.Id, r.PlaybookId, r.Name, r.VersionNumber, [], new UserRefDto(r.AuthorId, r.DisplayName), r.SubmittedAt!.Value))
            .ToList();
    }
}
