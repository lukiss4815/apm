using System.Text.RegularExpressions;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Apm.Infrastructure.Persistence;

/// <summary>
/// Lightweight unit of work over the shared <see cref="AppDbContext"/> (backend-architecture.md §8.4) and the single place
/// that translates database errors (architecture.md §2.2, api.md §6.2), from <c>SaveChangesAsync</c> and from <c>COMMIT</c>.
/// </summary>
internal sealed partial class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex) when (ex.Entries.Any(e => e.Entity is PlaybookVersion))
        {
            // Only versions carry a concurrency token (xmin, database.md §6). A 0-row write of anything else is a bug and
            // stays unhandled (500).
            throw new ConcurrencyConflictException(ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && Translate(pg, ex) is { } translated)
        {
            throw translated;
        }
    }

    public void ClearChanges() => db.ChangeTracker.Clear();

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        => new Transaction(await db.Database.BeginTransactionAsync(cancellationToken));

    /// <summary>
    /// The application exception for a PostgreSQL error, or <c>null</c> when it is not translated (it then propagates
    /// unchanged and becomes 500).
    /// </summary>
    internal static Exception? Translate(PostgresException pg, Exception thrown) => pg.SqlState switch
    {
        PostgresErrorCodes.UniqueViolation => new UniqueConstraintViolationException(pg.ConstraintName, thrown),

        // A trigger raises check_violation without a constraint name; the function is named in Where.
        PostgresErrorCodes.CheckViolation when string.IsNullOrEmpty(pg.ConstraintName) =>
            new DatabaseTriggerException(TriggerFunctionOf(pg.Where), pg.MessageText, thrown),
        PostgresErrorCodes.CheckViolation => new DatabaseCheckViolationException(pg.ConstraintName!, thrown),
        _ => null,
    };

    /// <summary><c>PL/pgSQL function trg_pvtg_group_active() line 4 at RAISE</c> → <c>trg_pvtg_group_active</c>.</summary>
    internal static string? TriggerFunctionOf(string? where)
    {
        if (where is null)
        {
            return null;
        }

        var match = TriggerFunctionPattern().Match(where);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"PL/pgSQL function (\w+)\(", RegexOptions.CultureInvariant)]
    private static partial Regex TriggerFunctionPattern();

    /// <summary>Disposing without <see cref="CommitAsync"/> rolls the transaction back (EF Core semantics).</summary>
    private sealed class Transaction(IDbContextTransaction transaction) : IUnitOfWorkTransaction
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            try
            {
                await transaction.CommitAsync(cancellationToken);
            }
            catch (PostgresException pg) when (Translate(pg, pg) is { } translated)
            {
                // Deferred constraints (e.g. the DEFERRABLE position uniques) are checked here, not by SaveChanges.
                throw translated;
            }
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
