using Apm.Application.Features.Modules;
using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

public interface IModuleRepository
{
    /// <summary>
    /// Read-only summaries ordered by FQCN (byte order). <paramref name="search"/> = case-insensitive substring of FQCN or
    /// short description (matched literally). Disabled modules only when <paramref name="includeDisabled"/>.
    /// </summary>
    Task<IReadOnlyList<ModuleSummaryDto>> ListAsync(string? search, bool includeDisabled, CancellationToken cancellationToken);

    /// <summary>Loads a module read-only, or <c>null</c>.</summary>
    Task<ModuleDefinition?> GetAsync(string fqcn, CancellationToken cancellationToken);

    /// <summary>Read-only modules with these FQCNs (disabled included), keyed by FQCN (ordinal); unknown ones are missing.</summary>
    Task<IReadOnlyDictionary<string, ModuleDefinition>> GetByFqcnsAsync(IReadOnlyCollection<string> fqcns, CancellationToken cancellationToken);

    /// <summary>
    /// Loads a module (tracked) and locks its row (<c>SELECT … FOR UPDATE</c>) until the transaction ends. Requires an open
    /// transaction (<see cref="IUnitOfWork.BeginTransactionAsync"/>). <c>null</c> when it does not exist.
    /// </summary>
    Task<ModuleDefinition?> FindForUpdateAsync(string fqcn, CancellationToken cancellationToken);

    /// <summary>All modules (tracked), for the import.</summary>
    Task<IReadOnlyList<ModuleDefinition>> ListAllTrackedAsync(CancellationToken cancellationToken);

    Task<bool> AnyAsync(CancellationToken cancellationToken);

    void Add(ModuleDefinition module);

    /// <summary>
    /// Takes the transaction-scoped advisory lock of the module import (<c>pg_advisory_xact_lock</c>), so concurrent imports
    /// run one after the other. Requires an open transaction (<see cref="IUnitOfWork.BeginTransactionAsync"/>).
    /// </summary>
    Task AcquireImportLockAsync(CancellationToken cancellationToken);
}
