using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class PlaybookRepository(AppDbContext db) : IPlaybookRepository
{
    private const string LikeEscape = "\\";

    public void Add(Playbook playbook) => db.Playbooks.Add(playbook);

    public Task<Playbook?> GetAsync(Guid id, CancellationToken cancellationToken)
        => db.Playbooks.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<Playbook?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        RowLocks.EnsureTransaction(db);

        // Not composed further (ToListAsync), so FOR UPDATE stays the top-level locking clause of the statement.
        var rows = await db.Playbooks.FromSql($"SELECT * FROM playbooks WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<Playbook?> FindForUpdateByVersionAsync(Guid versionId, CancellationToken cancellationToken)
    {
        RowLocks.EnsureTransaction(db);

        // One statement: the version's playbook id and the lock on that playbook row (the version row is not locked).
        var rows = await db.Playbooks
            .FromSql($"SELECT p.* FROM playbooks p WHERE p.id = (SELECT v.playbook_id FROM playbook_versions v WHERE v.id = {versionId}) FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<(IReadOnlyList<Playbook> Items, int TotalCount)> ListPageAsync(PlaybookListQuery query, CancellationToken cancellationToken)
    {
        var playbooks = db.Playbooks.AsNoTracking();
        if (!query.IncludeArchived)
        {
            playbooks = playbooks.Where(p => !p.IsArchived);
        }

        if (!string.IsNullOrEmpty(query.Search))
        {
            // Literal, case-insensitive substring of name or description (api.md §7): LIKE wildcards are escaped.
            var pattern = "%" + ModuleRepository.EscapeLike(query.Search) + "%";
            playbooks = playbooks.Where(p => EF.Functions.ILike(p.Name, pattern, LikeEscape)
                                             || (p.Description != null && EF.Functions.ILike(p.Description, pattern, LikeEscape)));
        }

        if (query.Status is { } status)
        {
            // Status of the latest version (by number).
            playbooks = playbooks.Where(p => db.PlaybookVersions
                .Where(v => v.PlaybookId == p.Id)
                .OrderByDescending(v => v.VersionNumber)
                .Select(v => v.Status)
                .First() == status);
        }

        var totalCount = await playbooks.CountAsync(cancellationToken);

        // Ties are broken by id so pages are stable (api.md §7). Names sort case-insensitively, byte order ("C"),
        // independent of the database's default collation.
        playbooks = query.Sort switch
        {
            PlaybookSort.UpdatedAtAsc => playbooks.OrderBy(p => p.UpdatedAt).ThenBy(p => p.Id),
            PlaybookSort.NameAsc => playbooks.OrderBy(p => EF.Functions.Collate(p.Name.ToLower(), "C")).ThenBy(p => p.Id),
            PlaybookSort.NameDesc => playbooks.OrderByDescending(p => EF.Functions.Collate(p.Name.ToLower(), "C")).ThenBy(p => p.Id),
            _ => playbooks.OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.Id),
        };

        var skip = (long)(query.Page - 1) * query.PageSize;
        if (skip >= totalCount)
        {
            // Out-of-range page → empty items, not an error.
            return ([], totalCount);
        }

        var items = await playbooks.Skip((int)skip).Take(query.PageSize).ToListAsync(cancellationToken);
        return (items, totalCount);
    }
}
