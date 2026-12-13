using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

/// <summary>Validation runs: inserted by validate (same transaction as its audit event), listed by <c>listValidations</c>.</summary>
internal sealed class ValidationRunRepository(AppDbContext db) : IValidationRunRepository
{
    public void Add(ValidationRun run) => db.ValidationRuns.Add(run);

    public async Task<IReadOnlyList<ValidationRun>> ListAsync(Guid versionId, CancellationToken cancellationToken)
        => await db.ValidationRuns.AsNoTracking()
            .Where(r => r.VersionId == versionId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Tool == ValidationTool.AnsibleLint ? 0 : 1)
            .ThenBy(r => r.Id)
            .ToListAsync(cancellationToken);
}
