using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Tests.Playbooks;

/// <summary>
/// <c>createDraft</c> losing a race (api.md §6.2): a unique violation on <c>playbook_versions_one_draft_uq</c> or
/// <c>playbook_versions_number_uq</c> becomes 409 <c>draft_already_exists</c>; any other unique violation is not mapped.
/// With the playbook row lock the race cannot be provoked through the API, so the mapping is tested with hand-written fakes.
/// </summary>
public sealed class CreateDraftRaceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("playbook_versions_one_draft_uq")]
    [InlineData("playbook_versions_number_uq")]
    public async Task Lost_race_on_the_draft_indexes_is_draft_already_exists(string index)
    {
        var store = new FakeStore { FailSaveWith = new UniqueConstraintViolationException(index) };

        var ex = await Assert.ThrowsAsync<AppException>(() => store.Handler().HandleAsync(store.Playbook.Id, TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.DraftAlreadyExists, ex.Code);
        Assert.False(store.Committed);
    }

    [Fact]
    public async Task Other_unique_violations_are_not_mapped()
    {
        var store = new FakeStore { FailSaveWith = new UniqueConstraintViolationException("some_other_uq") };

        await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => store.Handler().HandleAsync(store.Playbook.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Trigger_errors_map_to_host_group_archived_or_playbook_archived()
    {
        // Messages exactly as raised by reference/schema.sql.
        var groupStore = new FakeStore { FailSaveWith = new DatabaseTriggerException("trg_pvtg_group_active", "Host group is archived") };
        var group = await Assert.ThrowsAsync<DatabaseGuardConflictException>(() => groupStore.Handler().HandleAsync(groupStore.Playbook.Id, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.HostGroupArchived, group.Code);

        var archivedStore = new FakeStore
        {
            FailSaveWith = new DatabaseTriggerException("trg_playbook_versions_guard", "Cannot create a version of an archived playbook"),
        };
        var archived = await Assert.ThrowsAsync<DatabaseGuardConflictException>(() => archivedStore.Handler().HandleAsync(archivedStore.Playbook.Id, TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.PlaybookArchived, archived.Code);
    }

    [Theory]
    [InlineData("Only users with the Author role can create versions")] // role branch: api.md §6.2 "not in the table" → 500
    [InlineData("A new version must be a Draft")]
    public async Task Other_branches_of_the_same_trigger_are_not_mapped(string message)
    {
        var store = new FakeStore { FailSaveWith = new DatabaseTriggerException("trg_playbook_versions_guard", message) };

        var ex = await Assert.ThrowsAsync<DatabaseTriggerException>(() => store.Handler().HandleAsync(store.Playbook.Id, TestContext.Current.CancellationToken));

        Assert.Equal(message, ex.TriggerMessage);
    }

    [Fact]
    public async Task Without_a_failure_the_draft_copies_the_latest_version_and_writes_one_event()
    {
        var store = new FakeStore();

        await Assert.ThrowsAsync<NotSupportedException>(() => store.Handler().HandleAsync(store.Playbook.Id, TestContext.Current.CancellationToken)); // reader is not faked

        var draft = Assert.Single(store.AddedVersions);
        Assert.Equal(2, draft.VersionNumber);
        Assert.Equal(store.Source.Id, draft.ParentVersionId);
        Assert.Equal(AuditActions.VersionDraftCreated, Assert.Single(store.Events).Action);
        Assert.True(store.Committed);
    }

    private sealed class FakeStore : IPlaybookRepository, IPlaybookVersionRepository, IHostGroupRepository, IModuleRepository, IUserRepository,
        IAuditLog, IUnitOfWork, IUnitOfWorkTransaction, IPlaybookYamlGenerator, ICurrentUser
    {
        public FakeStore()
        {
            Playbook = Domain.Entities.Playbook.Create(Id, "P", null, Now);
            Source = PlaybookVersion.CreateFirst(Playbook.Id, Id, [], Now);
        }

        public Exception? FailSaveWith { get; init; }

        public Playbook Playbook { get; }

        public PlaybookVersion Source { get; }

        public List<PlaybookVersion> AddedVersions { get; } = [];

        public List<AuditEvent> Events { get; } = [];

        public bool Committed { get; private set; }

        public Guid Id { get; } = Guid.NewGuid();

        public string DisplayName => "Author";

        public IReadOnlyList<string> Roles => [AppRoles.Author];

        public CreateDraftHandler Handler() =>
            new(this, this, this, this, this, new PlaybookReader(this, this, this, this, this, this), this, TimeProvider.System);

        // IPlaybookRepository
        void IPlaybookRepository.Add(Playbook playbook) => throw new NotSupportedException();

        Task<Playbook?> IPlaybookRepository.GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<Playbook?> IPlaybookRepository.FindForUpdateAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<Playbook?>(Playbook);

        Task<Playbook?> IPlaybookRepository.FindForUpdateByVersionAsync(Guid versionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<(IReadOnlyList<Playbook> Items, int TotalCount)> IPlaybookRepository.ListPageAsync(PlaybookListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        // IPlaybookVersionRepository
        void IPlaybookVersionRepository.Add(PlaybookVersion version) => AddedVersions.Add(version);

        void IPlaybookVersionRepository.Remove(PlaybookVersion version) => throw new NotSupportedException();

        Task<PlaybookVersion?> IPlaybookVersionRepository.GetAsync(Guid id, bool withContent, bool tracked, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<PlaybookVersion?> IPlaybookVersionRepository.GetLatestWithContentAsync(Guid playbookId, CancellationToken cancellationToken) => Task.FromResult<PlaybookVersion?>(Source);

        Task<bool> IPlaybookVersionRepository.ExistsWithStatusAsync(Guid playbookId, VersionStatus status, CancellationToken cancellationToken) => Task.FromResult(false);

        Task<IReadOnlyList<VersionHead>> IPlaybookVersionRepository.GetHeadsAsync(IReadOnlyCollection<Guid> playbookIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyDictionary<Guid, IReadOnlyList<GroupRefDto>>> IPlaybookVersionRepository.GetTargetGroupsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyList<VersionSummaryDto>> IPlaybookVersionRepository.ListSummariesAsync(Guid playbookId, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<ReviewDto?> IPlaybookVersionRepository.GetReviewAsync(Guid versionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<(LatestRun? SyntaxCheck, LatestRun? Lint)> IPlaybookVersionRepository.GetLatestRunsAsync(Guid versionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        void IPlaybookVersionRepository.TrackAdded(VersionContentChanges changes) => throw new NotSupportedException();

        void IPlaybookVersionRepository.MarkSaved(PlaybookVersion version, uint expectedRowVersion) => throw new NotSupportedException();

        // IHostGroupRepository
        Task<IReadOnlyList<HostGroup>> IHostGroupRepository.ListAsync(bool includeArchived, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<HostGroup?> IHostGroupRepository.FindForUpdateAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<bool> IHostGroupRepository.NameExistsAsync(string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyList<string>> IHostGroupRepository.GetExistingNamesAsync(IReadOnlyCollection<string> names, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyDictionary<Guid, HostGroup>> IHostGroupRepository.GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, HostGroup>>(new Dictionary<Guid, HostGroup>());

        Task<IReadOnlyDictionary<Guid, HostGroup>> IHostGroupRepository.GetByIdsForShareAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        void IHostGroupRepository.Add(HostGroup group) => throw new NotSupportedException();

        // IModuleRepository
        Task<IReadOnlyList<Features.Modules.ModuleSummaryDto>> IModuleRepository.ListAsync(string? search, bool includeDisabled, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<ModuleDefinition?> IModuleRepository.GetAsync(string fqcn, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyDictionary<string, ModuleDefinition>> IModuleRepository.GetByFqcnsAsync(IReadOnlyCollection<string> fqcns, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<ModuleDefinition?> IModuleRepository.FindForUpdateAsync(string fqcn, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyList<ModuleDefinition>> IModuleRepository.ListAllTrackedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<bool> IModuleRepository.AnyAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        void IModuleRepository.Add(ModuleDefinition module) => throw new NotSupportedException();

        Task IModuleRepository.AcquireImportLockAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        // IUserRepository
        Task<Domain.Entities.User?> IUserRepository.FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<Domain.Entities.User?> IUserRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<IReadOnlyDictionary<Guid, string>> IUserRepository.GetDisplayNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => throw new NotSupportedException();

        void IUserRepository.Add(Domain.Entities.User user) => throw new NotSupportedException();

        // IAuditLog
        void IAuditLog.Add(AuditEvent auditEvent) => Events.Add(auditEvent);

        // IUnitOfWork + transaction
        Task IUnitOfWork.SaveChangesAsync(CancellationToken cancellationToken) => FailSaveWith is null ? Task.CompletedTask : Task.FromException(FailSaveWith);

        void IUnitOfWork.ClearChanges() => throw new NotSupportedException();

        Task<IUnitOfWorkTransaction> IUnitOfWork.BeginTransactionAsync(CancellationToken cancellationToken) => Task.FromResult<IUnitOfWorkTransaction>(this);

        Task IUnitOfWorkTransaction.CommitAsync(CancellationToken cancellationToken)
        {
            Committed = true;
            return Task.CompletedTask;
        }

        ValueTask IAsyncDisposable.DisposeAsync() => ValueTask.CompletedTask;

        // IPlaybookYamlGenerator
        GeneratedPlaybook IPlaybookYamlGenerator.Generate(PlaybookYamlInput input) => throw new NotSupportedException();
    }
}
