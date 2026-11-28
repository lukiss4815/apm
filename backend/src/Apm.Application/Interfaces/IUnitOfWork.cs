namespace Apm.Application.Interfaces;

/// <summary>Commits the changes collected by the repositories of the current request (one transaction per call).</summary>
public interface IUnitOfWork
{
    /// <summary>Saves all pending changes in one transaction.</summary>
    /// <exception cref="Common.Exceptions.UniqueConstraintViolationException">A unique index or constraint was violated (SQLSTATE 23505).</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Discards all tracked (pending and loaded) entities, e.g. after a failed save.</summary>
    void ClearChanges();
}
