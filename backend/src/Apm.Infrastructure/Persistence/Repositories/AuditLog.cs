using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Infrastructure.Persistence.Repositories;

/// <summary>Adds audit events to the shared context; they are written by the use case's <c>SaveChangesAsync</c> (same transaction).</summary>
internal sealed class AuditLog(AppDbContext db) : IAuditLog
{
    public void Add(AuditEvent auditEvent) => db.AuditEvents.Add(auditEvent);
}
