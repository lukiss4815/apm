using Apm.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Apm.Infrastructure.Persistence;

/// <summary>
/// The single EF Core context of APM. The model must stay equivalent to agent-docs/reference/schema.sql
/// (database.md §6–7; checked by the schema equivalence test).
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserIdentity> UserIdentities => Set<UserIdentity>();
    public DbSet<ModuleDefinition> ModuleDefinitions => Set<ModuleDefinition>();
    public DbSet<HostGroup> HostGroups => Set<HostGroup>();
    public DbSet<Playbook> Playbooks => Set<Playbook>();
    public DbSet<PlaybookVersion> PlaybookVersions => Set<PlaybookVersion>();
    public DbSet<PlaybookVersionTargetGroup> PlaybookVersionTargetGroups => Set<PlaybookVersionTargetGroup>();
    public DbSet<PlaybookTask> PlaybookTasks => Set<PlaybookTask>();
    public DbSet<ValidationRun> ValidationRuns => Set<ValidationRun>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // The reference schema declares every index explicitly; EF must not add one per foreign key (database.md §6).
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
