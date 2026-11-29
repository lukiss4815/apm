namespace Apm.Infrastructure.Persistence.Repositories;

internal static class RowLocks
{
    /// <summary>
    /// Row locks (<c>FOR UPDATE</c>) and transaction-scoped advisory locks last until the transaction ends; without an
    /// explicit transaction they would be released as soon as the statement finishes.
    /// </summary>
    public static void EnsureTransaction(AppDbContext db)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("This lock is transaction-scoped and needs an open transaction (IUnitOfWork.BeginTransactionAsync).");
        }
    }
}
