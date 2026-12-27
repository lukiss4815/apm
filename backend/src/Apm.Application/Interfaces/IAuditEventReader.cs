using Apm.Application.Features.Audit;

namespace Apm.Application.Interfaces;

/// <summary>Reads the audit log. Writing is <see cref="IAuditLog"/> (append-only).</summary>
public interface IAuditEventReader
{
    /// <summary>One page, newest first, ties by id; an out-of-range page is empty (api.md §7).</summary>
    Task<(IReadOnlyList<AuditEventDto> Items, int TotalCount)> ListPageAsync(AuditEventQuery query, CancellationToken cancellationToken);
}
