using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Apm.Infrastructure.Persistence.Configurations;

internal sealed class ModuleDefinitionConfiguration : IEntityTypeConfiguration<ModuleDefinition>
{
    public void Configure(EntityTypeBuilder<ModuleDefinition> builder)
    {
        builder.ToTable("module_definitions", t =>
        {
            t.HasCheckConstraint("module_definitions_fqcn_format", @"fqcn ~ '^[a-z0-9_]+\.[a-z0-9_]+\.[a-z0-9_]+$'");
            t.HasCheckConstraint("module_definitions_options_is_object", "jsonb_typeof(options_schema) = 'object'");
            t.HasCheckConstraint("module_definitions_constraints_is_object", "jsonb_typeof(constraints) = 'object'");
            t.HasCheckConstraint("module_definitions_basic_not_denied", "NOT (basic_options && denied_options)");
        });

        builder.HasKey(m => m.Fqcn).HasName("module_definitions_pkey");
        builder.Property(m => m.Fqcn).ValueGeneratedNever();
        builder.Property(m => m.ShortDescription).IsRequired();
        builder.Property(m => m.OptionsSchema).IsRequired().IsJsonbObject();
        builder.Property(m => m.Constraints).IsRequired().IsJsonbObject().HasSqlDefault("'{}'::jsonb");
        builder.Property(m => m.BasicOptions).IsRequired().HasSqlDefault("'{}'");
        builder.Property(m => m.DeniedOptions).IsRequired().HasSqlDefault("'{}'");
        builder.Property(m => m.AnsibleVersion).IsRequired();
        builder.Property(m => m.IsEnabled).HasSqlDefault("true");
        builder.Property(m => m.ImportedAt).HasSqlDefault("now()");
    }
}
