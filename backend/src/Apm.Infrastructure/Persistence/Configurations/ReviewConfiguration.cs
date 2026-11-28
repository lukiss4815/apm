using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> builder)
    {
        builder.ToTable("reviews", t =>
        {
            t.HasCheckConstraint("reviews_decision_valid", "decision IN ('Approved', 'Rejected')");
            t.HasCheckConstraint("reviews_comment_length", "comment IS NULL OR length(comment) <= 2000");
            t.HasCheckConstraint(
                "reviews_reject_needs_comment",
                "decision = 'Approved' OR length(trim(coalesce(comment, ''))) > 0");
        });

        builder.HasKey(r => r.Id).HasName("reviews_pkey");
        builder.Property(r => r.Decision).HasConversion<string>().IsRequired();
        builder.Property(r => r.Comment);
        builder.Property(r => r.CreatedAt).HasSqlDefault("now()");

        // At most one review per version is enforced by the unique index reviews_version_id_uq.
        builder.HasOne<PlaybookVersion>().WithMany()
            .HasForeignKey(r => r.VersionId)
            .HasConstraintName("reviews_version_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(r => r.ReviewerId)
            .HasConstraintName("reviews_reviewer_id_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => r.VersionId).IsUnique().HasDatabaseName("reviews_version_id_uq");
        builder.HasIndex(r => r.ReviewerId).HasDatabaseName("reviews_reviewer_idx");
    }
}
