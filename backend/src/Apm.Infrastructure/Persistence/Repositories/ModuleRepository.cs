using Apm.Application.Features.Modules;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class ModuleRepository(AppDbContext db) : IModuleRepository
{
    /// <summary>Constant key of the transaction-scoped advisory lock that serializes module imports (database.md §4).</summary>
    internal const long ImportLockKey = 0x41504D_0001; // "APM" + 1

    private const string LikeEscape = "\\";

    public async Task<IReadOnlyList<ModuleSummaryDto>> ListAsync(string? search, bool includeDisabled, CancellationToken cancellationToken)
    {
        var query = db.ModuleDefinitions.AsNoTracking();
        if (!includeDisabled)
        {
            query = query.Where(m => m.IsEnabled);
        }

        if (search is not null)
        {
            // Literal substring match (api.md §7): LIKE wildcards in the input are escaped.
            var pattern = "%" + EscapeLike(search) + "%";
            query = query.Where(m => EF.Functions.ILike(m.Fqcn, pattern, LikeEscape)
                                     || EF.Functions.ILike(m.ShortDescription, pattern, LikeEscape));
        }

        // "C" collation: byte order, independent of the database's default collation (api.md §1 "by fqcn ascending").
        return await query
            .OrderBy(m => EF.Functions.Collate(m.Fqcn, "C"))
            .Select(m => new ModuleSummaryDto(m.Fqcn, m.ShortDescription, m.IsEnabled))
            .ToListAsync(cancellationToken);
    }

    public Task<ModuleDefinition?> GetAsync(string fqcn, CancellationToken cancellationToken)
        => db.ModuleDefinitions.AsNoTracking().SingleOrDefaultAsync(m => m.Fqcn == fqcn, cancellationToken);

    public async Task<IReadOnlyDictionary<string, ModuleDefinition>> GetByFqcnsAsync(IReadOnlyCollection<string> fqcns, CancellationToken cancellationToken)
    {
        if (fqcns.Count == 0)
        {
            return new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);
        }

        return await db.ModuleDefinitions.AsNoTracking()
            .Where(m => fqcns.Contains(m.Fqcn))
            .ToDictionaryAsync(m => m.Fqcn, StringComparer.Ordinal, cancellationToken);
    }

    public async Task<ModuleDefinition?> FindForUpdateAsync(string fqcn, CancellationToken cancellationToken)
    {
        RowLocks.EnsureTransaction(db);

        // Not composed further (ToListAsync), so FOR UPDATE stays the top-level locking clause of the statement.
        var rows = await db.ModuleDefinitions.FromSql($"SELECT * FROM module_definitions WHERE fqcn = {fqcn} FOR UPDATE").ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public async Task<IReadOnlyList<ModuleDefinition>> ListAllTrackedAsync(CancellationToken cancellationToken)
        => await db.ModuleDefinitions.ToListAsync(cancellationToken);

    public Task<bool> AnyAsync(CancellationToken cancellationToken) => db.ModuleDefinitions.AnyAsync(cancellationToken);

    public void Add(ModuleDefinition module) => db.ModuleDefinitions.Add(module);

    public async Task AcquireImportLockAsync(CancellationToken cancellationToken)
    {
        RowLocks.EnsureTransaction(db);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({ImportLockKey})", cancellationToken);
    }

    internal static string EscapeLike(string value)
        => value.Replace(LikeEscape, LikeEscape + LikeEscape, StringComparison.Ordinal)
            .Replace("%", LikeEscape + "%", StringComparison.Ordinal)
            .Replace("_", LikeEscape + "_", StringComparison.Ordinal);
}
