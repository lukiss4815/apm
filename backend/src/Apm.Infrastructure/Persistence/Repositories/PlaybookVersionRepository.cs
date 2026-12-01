using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class PlaybookVersionRepository(AppDbContext db) : IPlaybookVersionRepository
{
    public void Add(PlaybookVersion version) => db.PlaybookVersions.Add(version);

    public void Remove(PlaybookVersion version) => db.PlaybookVersions.Remove(version);

    public Task<PlaybookVersion?> GetAsync(Guid id, bool withContent, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<PlaybookVersion> versions = db.PlaybookVersions;
        if (!tracked)
        {
            versions = versions.AsNoTracking();
        }

        if (withContent)
        {
            versions = versions.Include(v => v.Tasks).Include(v => v.TargetGroups).AsSplitQuery();
        }

        return versions.SingleOrDefaultAsync(v => v.Id == id, cancellationToken);
    }

    public Task<PlaybookVersion?> GetLatestWithContentAsync(Guid playbookId, CancellationToken cancellationToken)
        => db.PlaybookVersions.AsNoTracking()
            .Include(v => v.Tasks)
            .Include(v => v.TargetGroups)
            .AsSplitQuery()
            .Where(v => v.PlaybookId == playbookId)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ExistsWithStatusAsync(Guid playbookId, VersionStatus status, CancellationToken cancellationToken)
        => db.PlaybookVersions.AnyAsync(v => v.PlaybookId == playbookId && v.Status == status, cancellationToken);

    public async Task<IReadOnlyList<VersionHead>> GetHeadsAsync(IReadOnlyCollection<Guid> playbookIds, CancellationToken cancellationToken)
    {
        var rows = await db.PlaybookVersions.AsNoTracking()
            .Where(v => playbookIds.Contains(v.PlaybookId))
            .Select(v => new { v.PlaybookId, v.Id, v.VersionNumber, v.Status })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new VersionHead(r.PlaybookId, r.Id, r.VersionNumber, r.Status)).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<GroupRefDto>>> GetTargetGroupsAsync(
        IReadOnlyCollection<Guid> versionIds,
        CancellationToken cancellationToken)
    {
        var rows = await (
                from target in db.PlaybookVersionTargetGroups.AsNoTracking()
                join hostGroup in db.HostGroups.AsNoTracking() on target.GroupId equals hostGroup.Id
                where versionIds.Contains(target.VersionId)
                select new { target.VersionId, target.Position, hostGroup.Id, hostGroup.Name })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.VersionId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<GroupRefDto>)g.OrderBy(r => r.Position).Select(r => new GroupRefDto(r.Id, r.Name)).ToList());
    }

    public async Task<IReadOnlyList<VersionSummaryDto>> ListSummariesAsync(Guid playbookId, CancellationToken cancellationToken)
    {
        var rows = await (
                from version in db.PlaybookVersions.AsNoTracking()
                join user in db.Users.AsNoTracking() on version.CreatedBy equals user.Id
                where version.PlaybookId == playbookId
                orderby version.VersionNumber descending
                select new
                {
                    version.Id,
                    version.VersionNumber,
                    version.Status,
                    UserId = user.Id,
                    user.DisplayName,
                    version.CreatedAt,
                    version.SubmittedAt,
                    ReviewedAt = db.Reviews.Where(r => r.VersionId == version.Id).Select(r => (DateTimeOffset?)r.CreatedAt).FirstOrDefault(),
                })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new VersionSummaryDto(
                r.Id,
                r.VersionNumber,
                r.Status.ToString(),
                new UserRefDto(r.UserId, r.DisplayName),
                r.CreatedAt,
                r.SubmittedAt,
                r.ReviewedAt))
            .ToList();
    }

    public async Task<ReviewDto?> GetReviewAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var row = await (
                from review in db.Reviews.AsNoTracking()
                join user in db.Users.AsNoTracking() on review.ReviewerId equals user.Id
                where review.VersionId == versionId
                select new { review.Id, review.VersionId, UserId = user.Id, user.DisplayName, review.Decision, review.Comment, review.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new ReviewDto(row.Id, row.VersionId, new UserRefDto(row.UserId, row.DisplayName), row.Decision.ToString(), row.Comment, row.CreatedAt);
    }

    public async Task<(LatestRun? SyntaxCheck, LatestRun? Lint)> GetLatestRunsAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var syntaxCheck = await LatestRunAsync(versionId, ValidationTool.SyntaxCheck, cancellationToken);
        var lint = await LatestRunAsync(versionId, ValidationTool.AnsibleLint, cancellationToken);
        return (syntaxCheck, lint);
    }

    public void TrackAdded(VersionContentChanges changes)
    {
        // Explicitly Added: a new entity with a set (generated) key that is only reachable through a navigation would be
        // treated as an existing row by DetectChanges (UPDATE instead of INSERT).
        db.PlaybookTasks.AddRange(changes.AddedTasks);
        db.PlaybookVersionTargetGroups.AddRange(changes.AddedGroups);
    }

    public void MarkSaved(PlaybookVersion version, uint expectedRowVersion)
    {
        var entry = db.Entry(version);
        entry.Property(v => v.RowVersion).OriginalValue = expectedRowVersion;

        // Always written, even when the value did not change, so the UPDATE runs and xmin changes (database.md §6).
        entry.Property(v => v.UpdatedAt).IsModified = true;
    }

    private Task<LatestRun?> LatestRunAsync(Guid versionId, ValidationTool tool, CancellationToken cancellationToken)
        => db.ValidationRuns.AsNoTracking()
            .Where(r => r.VersionId == versionId && r.Tool == tool)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new LatestRun(r.Success, r.YamlSha256, r.CreatedAt))
            .FirstOrDefaultAsync(cancellationToken);
}
