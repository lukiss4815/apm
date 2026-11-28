using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class PlaybookVersionTargetGroupConfiguration : IEntityTypeConfiguration<PlaybookVersionTargetGroup>
{
    public void Configure(EntityTypeBuilder<PlaybookVersionTargetGroup> builder)
    {
        // The deferrable UNIQUE (version_id, position) pvtg_position_uq is added by the migration SQL, not the model (database.md §7).
        builder.ToTable("playbook_version_target_groups", t => t.HasCheckConstraint("pvtg_position_pos", "position > 0"));

        builder.HasKey(g => new { g.VersionId, g.GroupId }).HasName("playbook_version_target_groups_pkey");
        builder.Property(g => g.Position);

        builder.HasOne<HostGroup>().WithMany()
            .HasForeignKey(g => g.GroupId)
            .HasConstraintName("playbook_version_target_groups_group_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(g => g.GroupId).HasDatabaseName("pvtg_group_idx");
    }
}
