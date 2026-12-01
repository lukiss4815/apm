namespace Apm.Application.Interfaces;

/// <summary>
/// Commits the changes collected by the repositories of the current request (one transaction per call). Database errors
/// are translated in one place (architecture.md §2.2, api.md §6.2) – for <see cref="SaveChangesAsync"/> and for
/// <see cref="IUnitOfWorkTransaction.CommitAsync"/> alike (deferred constraints are checked at <c>COMMIT</c>):
/// <list type="bullet">
/// <item>a changed concurrency token → <see cref="Common.Exceptions.ConcurrencyConflictException"/> (409);</item>
/// <item>SQLSTATE 23505 → <see cref="Common.Exceptions.UniqueConstraintViolationException"/> (the use case maps it);</item>
/// <item>SQLSTATE 23514 from a trigger → <see cref="Common.Exceptions.DatabaseTriggerException"/> (the use case maps it);</item>
/// <item>SQLSTATE 23514 from a CHECK constraint → <see cref="Common.Exceptions.DatabaseCheckViolationException"/> (500);</item>
/// <item>any other error is not translated (500).</item>
/// </list>
/// </summary>
public interface IUnitOfWork
{
    /// <summary>Saves all pending changes in one transaction (or inside the transaction begun by <see cref="BeginTransactionAsync"/>).</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Discards all tracked (pending and loaded) entities, e.g. after a failed save.</summary>
    void ClearChanges();

    /// <summary>
    /// Begins an explicit transaction, for use cases that need several database commands to be atomic (e.g. a row lock or
    /// an advisory lock followed by the changes). Disposing it without <see cref="IUnitOfWorkTransaction.CommitAsync"/>
    /// rolls back.
    /// </summary>
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

/// <summary>An explicit database transaction; rolled back on dispose unless committed.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    /// <summary>Commits; errors raised at commit time are translated like those of <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}
