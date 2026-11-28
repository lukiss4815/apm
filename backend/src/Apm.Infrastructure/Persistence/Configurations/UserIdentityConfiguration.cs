using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class UserIdentityConfiguration : IEntityTypeConfiguration<UserIdentity>
{
    public void Configure(EntityTypeBuilder<UserIdentity> builder)
    {
        builder.ToTable("user_identities", t =>
        {
            t.HasCheckConstraint("user_identities_issuer_not_blank", "length(trim(issuer)) > 0");
            t.HasCheckConstraint("user_identities_subject_not_blank", "length(trim(subject)) > 0");
        });

        builder.HasKey(i => i.Id).HasName("user_identities_pkey");
        builder.Property(i => i.Issuer).IsRequired();
        builder.Property(i => i.Subject).IsRequired();
        builder.Property(i => i.CreatedAt).HasSqlDefault("now()");

        builder.HasIndex(i => new { i.Issuer, i.Subject }).IsUnique().HasDatabaseName("user_identities_issuer_subject_uq");
        builder.HasIndex(i => i.UserId).HasDatabaseName("user_identities_user_id_idx");
    }
}
