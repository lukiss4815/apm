using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class ValidationRunConfiguration : IEntityTypeConfiguration<ValidationRun>
{
    public void Configure(EntityTypeBuilder<ValidationRun> builder)
    {
        builder.ToTable("validation_runs", t =>
        {
            t.HasCheckConstraint("validation_runs_tool_valid", "tool IN ('syntax-check', 'ansible-lint')");
            t.HasCheckConstraint("validation_runs_issues_array", "jsonb_typeof(issues) = 'array'");
            t.HasCheckConstraint("validation_runs_sha_format", "yaml_sha256 ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("validation_runs_output_len", "length(output) <= 262144");
            t.HasCheckConstraint("validation_runs_duration_ok", "duration_ms IS NULL OR duration_ms >= 0");
        });

        builder.HasKey(r => r.Id).HasName("validation_runs_pkey");
        builder.Property(r => r.Tool).HasConversion(MappingExtensions.ValidationToolConverter).IsRequired();
        builder.Property(r => r.ToolVersion);
        builder.Property(r => r.Success);
        builder.Property(r => r.Issues).IsRequired().IsJsonbArray().HasSqlDefault("'[]'::jsonb");
        builder.Property(r => r.Output).IsRequired().HasSqlDefault("''");
        builder.Property(r => r.YamlSha256).IsRequired().HasColumnName("yaml_sha256");
        builder.Property(r => r.DurationMs);
        builder.Property(r => r.CreatedAt).HasSqlDefault("now()");

        builder.HasOne<PlaybookVersion>().WithMany()
            .HasForeignKey(r => r.VersionId)
            .HasConstraintName("validation_runs_version_id_fkey")
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(r => r.CreatedBy)
            .HasConstraintName("validation_runs_created_by_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.VersionId, r.Tool, r.CreatedAt })
            .IsDescending(false, false, true)
            .HasDatabaseName("validation_runs_version_latest_idx");
    }
}
