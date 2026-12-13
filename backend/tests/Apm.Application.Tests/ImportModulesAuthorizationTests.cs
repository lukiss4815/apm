using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Modules;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Tests;

/// <summary>
/// The Admin entry point of the import use case checks the role itself (defence in depth behind the RequireAdmin policy):
/// a non-Admin is rejected before the configuration is read or the tooling is called. The seeding path has no user.
/// </summary>
public sealed class ImportModulesAuthorizationTests
{
    [Theory]
    [InlineData]
    [InlineData(AppRoles.Author)]
    [InlineData(AppRoles.Reviewer)]
    [InlineData(AppRoles.Author, AppRoles.Reviewer)]
    public async Task A_non_admin_is_forbidden_before_config_or_tooling_are_touched(params string[] roles)
    {
        var fakes = new Fakes();

        var error = await Assert.ThrowsAsync<AppException>(
            () => fakes.Handler().HandleAsync(new User(roles), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.Forbidden, error.Code);
        Assert.Equal(0, fakes.Config.Loads);
        Assert.Equal(0, fakes.Tooling.Calls);
        Assert.Equal(0, fakes.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task An_admin_passes_the_role_check_and_reaches_the_configuration()
    {
        var fakes = new Fakes();

        // The fake configuration is empty, so the import stops at the configuration check – after the role check.
        var error = await Assert.ThrowsAsync<AppException>(
            () => fakes.Handler().HandleAsync(new User([AppRoles.Admin]), TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ModuleImportFailed, error.Code);
        Assert.Equal(1, fakes.Config.Loads);
        Assert.Equal(0, fakes.Tooling.Calls);
    }

    private sealed class Fakes
    {
        public FakeConfigSource Config { get; } = new();
        public FakeTooling Tooling { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; } = new();

        public ImportModulesHandler Handler() =>
            new(Config, Tooling, new FakeModules(), new FakeAuditLog(), UnitOfWork, TimeProvider.System);
    }

    private sealed class User(IReadOnlyList<string> roles) : ICurrentUser
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string DisplayName => "Test";
        public IReadOnlyList<string> Roles { get; } = roles;
    }

    private sealed class FakeConfigSource : IModuleCatalogConfigSource
    {
        public int Loads { get; private set; }

        public Task<ModuleCatalogConfig> LoadAsync(CancellationToken cancellationToken)
        {
            Loads++;
            return Task.FromResult(new ModuleCatalogConfig(AnsibleCore: null, Modules: null));
        }
    }

    private sealed class FakeTooling : IAnsibleTooling
    {
        public int Calls { get; private set; }

        public Task<ModuleDocs> GetModuleDocsAsync(IReadOnlyList<string> fqcns, CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("The tooling must not be called.");
        }

        public Task<ToolValidation> ValidateAsync(string yaml, IReadOnlyList<string> groups, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The tooling must not be called.");
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Transactions { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Nothing may be saved.");

        public void ClearChanges()
        {
        }

        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        {
            Transactions++;
            throw new InvalidOperationException("No transaction may be started.");
        }
    }

    private sealed class FakeModules : IModuleRepository
    {
        public Task<IReadOnlyList<ModuleSummaryDto>> ListAsync(string? search, bool includeDisabled, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ModuleDefinition?> GetAsync(string fqcn, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, ModuleDefinition>> GetByFqcnsAsync(IReadOnlyCollection<string> fqcns, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ModuleDefinition?> FindForUpdateAsync(string fqcn, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ModuleDefinition>> ListAllTrackedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> AnyAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(ModuleDefinition module) => throw new NotSupportedException();

        public Task AcquireImportLockAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeAuditLog : IAuditLog
    {
        public void Add(AuditEvent auditEvent) => throw new NotSupportedException();
    }
}
