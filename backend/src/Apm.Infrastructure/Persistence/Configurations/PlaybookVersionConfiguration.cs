using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class PlaybookVersionConfiguration : IEntityTypeConfiguration<PlaybookVersion>
{
    public void Configure(EntityTypeBuilder<PlaybookVersion> builder)
    {
        builder.ToTable("playbook_versions", t =>
        {
            t.HasCheckConstraint("playbook_versions_number_pos", "version_number > 0");
            t.HasCheckConstraint("playbook_versions_not_own_parent", "parent_version_id IS DISTINCT FROM id");
            t.HasCheckConstraint("playbook_versions_status_valid", "status IN ('Draft', 'InReview', 'Approved', 'Rejected')");
            t.HasCheckConstraint(
                "playbook_versions_submitted_consistent",
                "(status = 'Draft' AND submitted_at IS NULL AND generated_yaml IS NULL) "
                + "OR (status <> 'Draft' AND submitted_at IS NOT NULL AND generated_yaml IS NOT NULL)");
        });

        builder.HasKey(v => v.Id).HasName("playbook_versions_pkey");
        builder.Property(v => v.VersionNumber);
        builder.Property(v => v.Status).HasConversion<string>().IsRequired().HasSqlDefault("'Draft'");
        builder.Property(v => v.Become).HasSqlDefault("false");
        builder.Property(v => v.GatherFacts).HasSqlDefault("true");
        builder.Property(v => v.GeneratedYaml);
        builder.Property(v => v.CreatedAt).HasSqlDefault("now()");
        builder.Property(v => v.UpdatedAt).HasSqlDefault("now()");
        builder.Property(v => v.SubmittedAt);

        // System column xmin as optimistic concurrency token; the explicit name prevents the snake_case "row_version".
        builder.Property(v => v.RowVersion).HasColumnName("xmin").IsRowVersion();

        // Computed views of the state, not columns.
        builder.Ignore(v => v.IsDraft);
        builder.Ignore(v => v.OrderedTasks);
        builder.Ignore(v => v.OrderedGroupIds);

        builder.HasOne<Playbook>().WithMany()
            .HasForeignKey(v => v.PlaybookId)
            .HasConstraintName("playbook_versions_playbook_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PlaybookVersion>().WithMany()
            .HasForeignKey(v => v.ParentVersionId)
            .HasConstraintName("playbook_versions_parent_version_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(v => v.CreatedBy)
            .HasConstraintName("playbook_versions_created_by_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(v => v.Tasks).WithOne()
            .HasForeignKey(t => t.VersionId)
            .HasConstraintName("playbook_tasks_version_id_fkey")
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(v => v.TargetGroups).WithOne()
            .HasForeignKey(g => g.VersionId)
            .HasConstraintName("playbook_version_target_groups_version_id_fkey")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(v => new { v.PlaybookId, v.VersionNumber }).IsUnique().HasDatabaseName("playbook_versions_number_uq");
        builder.HasIndex(v => v.PlaybookId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("playbook_versions_one_draft_uq");
        builder.HasIndex(v => v.SubmittedAt).HasFilter("status = 'InReview'").HasDatabaseName("playbook_versions_in_review_idx");
        builder.HasIndex(v => v.CreatedBy).HasDatabaseName("playbook_versions_created_by_idx");
        builder.HasIndex(v => v.ParentVersionId).HasFilter("parent_version_id IS NOT NULL").HasDatabaseName("playbook_versions_parent_idx");
    }
}
