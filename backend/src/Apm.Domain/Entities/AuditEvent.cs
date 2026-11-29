using System.Text.Json.Nodes;

namespace Apm.Domain.Entities;

/// <summary>Append-only audit log entry. <see cref="VersionId"/> has no foreign key so deleted drafts keep their trail.</summary>
public class AuditEvent
{
    private AuditEvent()
    {
        Action = string.Empty;
        EntityType = string.Empty;
        EntityId = string.Empty;
        Details = [];
    }

    public Guid Id { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary><c>null</c> = system action.</summary>
    public Guid? ActorId { get; private set; }

    public string Action { get; private set; }
    public string EntityType { get; private set; }
    public string EntityId { get; private set; }
    public Guid? PlaybookId { get; private set; }
    public Guid? VersionId { get; private set; }
    public JsonObject Details { get; private set; }

    /// <summary>A new event; <paramref name="actorId"/> <c>null</c> = system action (e.g. startup seeding).</summary>
    public static AuditEvent Create(
        DateTimeOffset occurredAt,
        Guid? actorId,
        string action,
        string entityType,
        string entityId,
        JsonObject? details = null,
        Guid? playbookId = null,
        Guid? versionId = null)
    {
        if (!AuditActions.All.Contains(action, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown audit action '{action}'.", nameof(action));
        }

        return new AuditEvent
        {
            Id = Guid.CreateVersion7(occurredAt),
            OccurredAt = occurredAt,
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            PlaybookId = playbookId,
            VersionId = versionId,
            Details = details ?? [],
        };
    }
}
