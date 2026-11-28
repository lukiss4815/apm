using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class PlaybookConfiguration : IEntityTypeConfiguration<Playbook>
{
    public void Configure(EntityTypeBuilder<Playbook> builder)
    {
        builder.ToTable("playbooks", t =>
        {
            t.HasCheckConstraint("playbooks_name_not_blank", "length(trim(name)) > 0");
            t.HasCheckConstraint("playbooks_name_length", "length(name) <= 200");
            t.HasCheckConstraint("playbooks_description_len", "description IS NULL OR length(description) <= 2000");
        });

        builder.HasKey(p => p.Id).HasName("playbooks_pkey");
        builder.Property(p => p.Name).IsRequired();
        builder.Property(p => p.Description);
        builder.Property(p => p.IsArchived).HasSqlDefault("false");
        builder.Property(p => p.CreatedAt).HasSqlDefault("now()");
        builder.Property(p => p.UpdatedAt).HasSqlDefault("now()");

        builder.HasOne<User>().WithMany()
            .HasForeignKey(p => p.OwnerId)
            .HasConstraintName("playbooks_owner_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => p.OwnerId).HasDatabaseName("playbooks_owner_idx");
        builder.HasIndex(p => p.UpdatedAt).IsDescending().HasFilter("NOT is_archived").HasDatabaseName("playbooks_updated_idx");
    }
}
