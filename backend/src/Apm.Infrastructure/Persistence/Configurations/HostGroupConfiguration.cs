using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class HostGroupConfiguration : IEntityTypeConfiguration<HostGroup>
{
    public void Configure(EntityTypeBuilder<HostGroup> builder)
    {
        builder.ToTable("host_groups", t =>
        {
            t.HasCheckConstraint(
                "host_groups_name_format",
                "name ~ '^[a-z][a-z0-9_]{0,62}$' AND name NOT IN ('all', 'ungrouped', 'localhost')");
            t.HasCheckConstraint("host_groups_description_len", "description IS NULL OR length(description) <= 500");
        });

        builder.HasKey(g => g.Id).HasName("host_groups_pkey");
        builder.Property(g => g.Name).IsRequired();
        builder.Property(g => g.Description);
        builder.Property(g => g.IsArchived).HasSqlDefault("false");
        builder.Property(g => g.CreatedAt).HasSqlDefault("now()");
        builder.Property(g => g.UpdatedAt).HasSqlDefault("now()");

        builder.HasOne<User>().WithMany()
            .HasForeignKey(g => g.CreatedBy)
            .HasConstraintName("host_groups_created_by_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(g => g.Name).IsUnique().HasDatabaseName("host_groups_name_uq");
    }
}
