using Apm.Application.Interfaces;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class HostGroupRepository(AppDbContext db) : IHostGroupRepository
{
    public async Task<IReadOnlyList<HostGroup>> ListAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        var query = db.HostGroups.AsNoTracking();
        if (!includeArchived)
        {
            query = query.Where(g => !g.IsArchived);
        }

        // "C" collation: byte order, independent of the database's default collation (api.md §1 "by name ascending").
        return await query.OrderBy(g => EF.Functions.Collate(g.Name, "C")).ToListAsync(cancellationToken);
    }

    public async Task<HostGroup?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        RowLocks.EnsureTransaction(db);

        // Not composed further (ToListAsync), so FOR UPDATE stays the top-level locking clause of the statement.
        var rows = await db.HostGroups.FromSql($"SELECT * FROM host_groups WHERE id = {id} FOR UPDATE").ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public Task<bool> NameExistsAsync(string name, CancellationToken cancellationToken)
        => db.HostGroups.AnyAsync(g => g.Name == name, cancellationToken);

    public async Task<IReadOnlyList<string>> GetExistingNamesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken)
        => await db.HostGroups.Where(g => names.Contains(g.Name)).Select(g => g.Name).ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, HostGroup>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, HostGroup>();
        }

        return await db.HostGroups.AsNoTracking().Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, cancellationToken);
    }

    public void Add(HostGroup group) => db.HostGroups.Add(group);
}
