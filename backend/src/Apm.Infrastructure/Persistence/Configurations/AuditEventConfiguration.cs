using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable("audit_events", t =>
        {
            t.HasCheckConstraint(
                "audit_events_action_valid",
                "action IN ("
                + "'playbook.created', 'playbook.updated', 'playbook.archived', "
                + "'version.draft_created', 'version.draft_saved', 'version.draft_deleted', "
                + "'version.validated', 'version.submitted', 'version.approved', 'version.rejected', "
                + "'version.downloaded', "
                + "'host_group.created', 'host_group.updated', 'host_group.archived', "
                + "'module.imported', 'module.enabled', 'module.disabled')");
            t.HasCheckConstraint(
                "audit_events_entity_type_valid",
                "entity_type IN ('playbook', 'version', 'host_group', 'module')");
            t.HasCheckConstraint("audit_events_details_is_object", "jsonb_typeof(details) = 'object'");
        });

        builder.HasKey(e => e.Id).HasName("audit_events_pkey");
        builder.Property(e => e.OccurredAt).HasSqlDefault("now()");
        builder.Property(e => e.Action).IsRequired();
        builder.Property(e => e.EntityType).IsRequired();
        builder.Property(e => e.EntityId).IsRequired();

        // No foreign key on version_id on purpose: deleted drafts keep their audit trail.
        builder.Property(e => e.VersionId);
        builder.Property(e => e.Details).IsRequired().IsJsonbObject().HasSqlDefault("'{}'::jsonb");

        builder.HasOne<User>().WithMany()
            .HasForeignKey(e => e.ActorId)
            .HasConstraintName("audit_events_actor_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Playbook>().WithMany()
            .HasForeignKey(e => e.PlaybookId)
            .HasConstraintName("audit_events_playbook_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => e.OccurredAt).IsDescending().HasDatabaseName("audit_events_occurred_idx");
        builder.HasIndex(e => new { e.PlaybookId, e.OccurredAt })
            .IsDescending(false, true)
            .HasFilter("playbook_id IS NOT NULL")
            .HasDatabaseName("audit_events_playbook_idx");
        builder.HasIndex(e => new { e.ActorId, e.OccurredAt })
            .IsDescending(false, true)
            .HasFilter("actor_id IS NOT NULL")
            .HasDatabaseName("audit_events_actor_idx");
    }
}
