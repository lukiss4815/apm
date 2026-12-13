using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

/// <summary>Validation runs (append-only, database.md §4): stored by validate, read by <c>listValidations</c>.</summary>
public interface IValidationRunRepository
{
    void Add(ValidationRun run);

    /// <summary>
    /// Runs of a version, newest first: <c>created_at</c> descending; within one request (shared <c>created_at</c>) the
    /// ansible-lint run first, because it ran after syntax-check; then by id.
    /// </summary>
    Task<IReadOnlyList<ValidationRun>> ListAsync(Guid versionId, CancellationToken cancellationToken);
}
