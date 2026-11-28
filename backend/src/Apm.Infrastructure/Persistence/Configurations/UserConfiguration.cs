using Apm.Domain;
using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    /// <summary>Constant seed timestamp of the system user (HasData values must be constants, database.md §9).</summary>
    private static readonly DateTimeOffset SystemUserCreatedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", t =>
        {
            t.HasCheckConstraint("users_display_name_not_blank", "length(trim(display_name)) > 0");
            t.HasCheckConstraint("users_roles_valid", "roles <@ ARRAY['Author', 'Reviewer', 'Admin']::text[]");
        });

        builder.HasKey(u => u.Id).HasName("users_pkey");
        builder.Property(u => u.Email);
        builder.Property(u => u.DisplayName).IsRequired();
        builder.Property(u => u.Roles).IsRequired().HasSqlDefault("'{}'");
        builder.Property(u => u.CreatedAt).HasSqlDefault("now()");
        builder.Property(u => u.LastSeenAt);

        builder.HasMany(u => u.Identities)
            .WithOne(i => i.User)
            .HasForeignKey(i => i.UserId)
            .HasConstraintName("user_identities_user_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasData(new
        {
            Id = SystemUser.Id,
            Email = (string?)null,
            DisplayName = SystemUser.DisplayName,
            Roles = Array.Empty<string>(),
            CreatedAt = SystemUserCreatedAt,
            LastSeenAt = (DateTimeOffset?)null,
        });
    }
}
