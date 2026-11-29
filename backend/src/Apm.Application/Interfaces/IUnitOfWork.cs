namespace Apm.Application.Interfaces;

/// <summary>Commits the changes collected by the repositories of the current request (one transaction per call).</summary>
public interface IUnitOfWork
{
    /// <summary>Saves all pending changes in one transaction (or inside the transaction begun by <see cref="BeginTransactionAsync"/>).</summary>
    /// <exception cref="Common.Exceptions.UniqueConstraintViolationException">A unique index or constraint was violated (SQLSTATE 23505).</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Discards all tracked (pending and loaded) entities, e.g. after a failed save.</summary>
    void ClearChanges();

    /// <summary>
    /// Begins an explicit transaction, for use cases that need several database commands to be atomic (e.g. an advisory
    /// lock followed by the changes). Disposing it without <see cref="IUnitOfWorkTransaction.CommitAsync"/> rolls back.
    /// </summary>
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}

/// <summary>An explicit database transaction; rolled back on dispose unless committed.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
