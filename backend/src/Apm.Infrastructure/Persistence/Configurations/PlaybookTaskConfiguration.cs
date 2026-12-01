using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class PlaybookTaskConfiguration : IEntityTypeConfiguration<PlaybookTask>
{
    public void Configure(EntityTypeBuilder<PlaybookTask> builder)
    {
        // The deferrable UNIQUE (version_id, position) playbook_tasks_position_uq is added by the migration SQL (database.md §7).
        builder.ToTable("playbook_tasks", t =>
        {
            t.HasCheckConstraint("playbook_tasks_position_pos", "position > 0");
            t.HasCheckConstraint("playbook_tasks_name_not_blank", "length(trim(name)) > 0");
            t.HasCheckConstraint("playbook_tasks_name_length", "length(name) <= 200");
            t.HasCheckConstraint("playbook_tasks_params_is_object", "jsonb_typeof(params) = 'object'");
            t.HasCheckConstraint(
                "playbook_tasks_when_fact_valid",
                "when_fact IN ('os_family', 'distribution', 'distribution_major_version')");
            t.HasCheckConstraint("playbook_tasks_when_operator_valid", "when_operator IN ('==', '!=')");
            t.HasCheckConstraint("playbook_tasks_when_value_format", "when_value ~ '^[A-Za-z0-9._-]{1,64}$'");
            t.HasCheckConstraint(
                "playbook_tasks_when_complete",
                "(when_fact IS NULL) = (when_operator IS NULL) AND (when_fact IS NULL) = (when_value IS NULL)");
        });

        builder.HasKey(t => t.Id).HasName("playbook_tasks_pkey");
        builder.Property(t => t.Position);
        builder.Property(t => t.Name).IsRequired();
        builder.Property(t => t.ModuleFqcn).IsRequired();
        builder.Property(t => t.Params).IsRequired().IsJsonbObject().HasSqlDefault("'{}'::jsonb");
        builder.Property(t => t.WhenFact);
        builder.Property(t => t.WhenOperator);
        builder.Property(t => t.WhenValue);
        builder.Property(t => t.Become);
        builder.Property(t => t.ChangedWhen);
        builder.Ignore(t => t.Condition); // computed from the when_* columns

        builder.HasOne<ModuleDefinition>().WithMany()
            .HasForeignKey(t => t.ModuleFqcn)
            .HasConstraintName("playbook_tasks_module_fqcn_fkey")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => t.ModuleFqcn).HasDatabaseName("playbook_tasks_module_idx");
    }
}
