using System.Text.Json.Nodes;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary><c>listPlaybooks</c>: paged, filtered and sorted in the database (api.md §7).</summary>
public sealed class ListPlaybooksHandler(IPlaybookRepository playbooks, PlaybookReader reader)
{
    public async Task<PlaybookPageDto> HandleAsync(PlaybookListQuery query, CancellationToken cancellationToken)
    {
        var (items, totalCount) = await playbooks.ListPageAsync(query, cancellationToken);
        var summaries = await reader.SummariesAsync(items, cancellationToken);
        return new PlaybookPageDto(summaries, query.Page, query.PageSize, totalCount);
    }
}

/// <summary><c>createPlaybook</c> (Author): the playbook and version 1 (Draft) in one transaction (api.md §4).</summary>
public sealed class CreatePlaybookHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IHostGroupRepository hostGroups,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    Level1Validator validator,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.GroupArchived];

    public async Task<PlaybookDto> HandleAsync(PlaybookFieldsInput input, CancellationToken cancellationToken)
    {
        if (!PlaybookPermissions.CanCreateDraft(currentUser))
        {
            throw PlaybookErrors.Forbidden("Only an Author can create playbooks.");
        }

        var groupIds = input.TargetGroupIds ?? [];
        var groups = await hostGroups.GetByIdsAsync(groupIds.Distinct().ToList(), cancellationToken);
        var result = validator.ValidatePlaybook(Level1Operation.CreatePlaybook, input, groups);
        if (!result.IsValid)
        {
            throw new RequestValidationException(result.Errors);
        }

        var now = timeProvider.GetUtcNow();
        var playbook = Playbook.Create(currentUser.Id, input.Name, input.Description, now);
        var version = PlaybookVersion.CreateFirst(playbook.Id, currentUser.Id, groupIds, now);
        playbooks.Add(playbook);
        versions.Add(version);
        auditLog.Add(PlaybookAudit.Playbook(AuditActions.PlaybookCreated, playbook, currentUser.Id, now, new JsonObject { ["name"] = playbook.Name }));
        auditLog.Add(PlaybookAudit.DraftCreated(version, currentUser.Id, now));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            // A selected group was archived after level 1 read it (api.md §6.2).
            throw conflict;
        }

        return await reader.DetailsAsync(playbook, cancellationToken);
    }
}

/// <summary><c>getPlaybook</c>.</summary>
public sealed class GetPlaybookHandler(IPlaybookRepository playbooks, PlaybookReader reader)
{
    public async Task<PlaybookDto> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var playbook = await playbooks.GetAsync(id, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        return await reader.DetailsAsync(playbook, cancellationToken);
    }
}

/// <summary><c>updatePlaybook</c> (owner or Admin): name and description; a request that changes nothing writes nothing.</summary>
public sealed class UpdatePlaybookHandler(
    IPlaybookRepository playbooks,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    Level1Validator validator,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly IReadOnlyDictionary<Guid, HostGroup> NoGroups = new Dictionary<Guid, HostGroup>();

    public async Task<PlaybookDto> HandleAsync(Guid id, PlaybookFieldsInput input, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateAsync(id, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        if (!PlaybookPermissions.CanManage(currentUser, playbook))
        {
            throw PlaybookErrors.Forbidden("Only the owner or an Admin can change the playbook.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        var result = validator.ValidatePlaybook(Level1Operation.UpdatePlaybook, input with { TargetGroupIds = null }, NoGroups);
        if (!result.IsValid)
        {
            throw new RequestValidationException(result.Errors);
        }

        var now = timeProvider.GetUtcNow();
        var changed = playbook.Update(input.Name, input.Description, now);
        if (changed.Count > 0)
        {
            var details = new JsonObject { ["changed"] = new JsonArray(changed.Select(c => (JsonNode)c).ToArray()) };
            auditLog.Add(PlaybookAudit.Playbook(AuditActions.PlaybookUpdated, playbook, currentUser.Id, now, details));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return await reader.DetailsAsync(playbook, cancellationToken);
    }
}

/// <summary><c>archivePlaybook</c> (owner or Admin): irreversible; not while a version is InReview.</summary>
public sealed class ArchivePlaybookHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.ArchiveWithVersionInReview];

    public async Task HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateAsync(id, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        if (!PlaybookPermissions.CanManage(currentUser, playbook))
        {
            throw PlaybookErrors.Forbidden("Only the owner or an Admin can archive the playbook.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (await versions.ExistsWithStatusAsync(playbook.Id, VersionStatus.InReview, cancellationToken))
        {
            throw PlaybookErrors.HasVersionInReview();
        }

        var now = timeProvider.GetUtcNow();
        playbook.Archive(now);
        auditLog.Add(PlaybookAudit.Playbook(AuditActions.PlaybookArchived, playbook, currentUser.Id, now));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            throw conflict;
        }
    }
}
