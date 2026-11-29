using Apm.Domain.Entities;

namespace Apm.Application.Interfaces;

/// <summary>Append-only audit log. Events are written by the next <see cref="IUnitOfWork.SaveChangesAsync"/>, in the same transaction as the change.</summary>
public interface IAuditLog
{
    void Add(AuditEvent auditEvent);
}
