using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Apm.Infrastructure.Persistence;

/// <summary>Lightweight unit of work over the shared <see cref="AppDbContext"/> (backend-architecture.md §8.4).</summary>
internal sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            throw new UniqueConstraintViolationException(pg.ConstraintName, ex);
        }
    }

    public void ClearChanges() => db.ChangeTracker.Clear();
}
