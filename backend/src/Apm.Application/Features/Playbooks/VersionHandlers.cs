using System.Text;
using System.Text.Json.Nodes;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary><c>listVersions</c>: newest first.</summary>
public sealed class ListVersionsHandler(IPlaybookRepository playbooks, IPlaybookVersionRepository versions)
{
    public async Task<IReadOnlyList<VersionSummaryDto>> HandleAsync(Guid playbookId, CancellationToken cancellationToken)
    {
        _ = await playbooks.GetAsync(playbookId, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        return await versions.ListSummariesAsync(playbookId, cancellationToken);
    }
}

/// <summary>
/// <c>createDraft</c> (Author): a copy of the latest version (any status) without its archived target groups (positions
/// renumbered), <c>parent_version_id</c> = source, number = max + 1 (workflow.md §2).
/// </summary>
public sealed class CreateDraftHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IHostGroupRepository hostGroups,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public const string OneDraftIndex = "playbook_versions_one_draft_uq";
    public const string NumberIndex = "playbook_versions_number_uq";

    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.GroupArchived, PlaybookTriggerCases.VersionOfArchivedPlaybook];

    public async Task<PlaybookVersionDto> HandleAsync(Guid playbookId, CancellationToken cancellationToken)
    {
        // The playbook row lock serializes concurrent create-draft requests: the second one sees the first one's Draft.
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateAsync(playbookId, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        if (!PlaybookPermissions.CanCreateDraft(currentUser))
        {
            throw PlaybookErrors.Forbidden("Only an Author can create a Draft.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (await versions.ExistsWithStatusAsync(playbook.Id, VersionStatus.Draft, cancellationToken))
        {
            throw PlaybookErrors.DraftAlreadyExists();
        }

        var source = await versions.GetLatestWithContentAsync(playbook.Id, cancellationToken)
                     ?? throw new InvalidOperationException($"Playbook '{playbook.Id}' has no version.");
        var groups = await hostGroups.GetByIdsAsync(source.OrderedGroupIds, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var draft = PlaybookVersion.CreateDraftFrom(
            source,
            source.VersionNumber + 1,
            currentUser.Id,
            groupId => groups.TryGetValue(groupId, out var group) && !group.IsArchived,
            now);
        versions.Add(draft);
        playbook.Touch(now);
        auditLog.Add(PlaybookAudit.DraftCreated(draft, currentUser.Id, now));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName is OneDraftIndex or NumberIndex)
        {
            // A concurrent create-draft committed first (api.md §6.2).
            throw PlaybookErrors.DraftAlreadyExists();
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            throw conflict;
        }

        return await reader.VersionAsync(draft, playbook, cancellationToken);
    }
}

/// <summary><c>getVersion</c>: tasks, target groups, review and validation state.</summary>
public sealed class GetVersionHandler(IPlaybookRepository playbooks, IPlaybookVersionRepository versions, PlaybookReader reader)
{
    public async Task<PlaybookVersionDto> HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var version = await versions.GetAsync(versionId, withContent: true, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        var playbook = await playbooks.GetAsync(version.PlaybookId, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();
        return await reader.VersionAsync(version, playbook, cancellationToken);
    }
}

/// <summary>
/// <c>updateDraft</c> (version author with the Author role): full replace of settings, target groups and tasks. Order of
/// checks (api.md §3): 404 → 403 → 409 (<c>playbook_archived</c> &gt; <c>version_not_draft</c> &gt;
/// <c>concurrency_conflict</c>, a stale rowVersion before level 1) → level 1 (400).
/// </summary>
public sealed class UpdateDraftHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    Level1Validator validator,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly TriggerCase[] Triggers =
        [PlaybookTriggerCases.GroupArchived, PlaybookTriggerCases.ChildrenOfNonDraft, PlaybookTriggerCases.UpdateOfNonDraft];

    public async Task<PlaybookVersionDto> HandleAsync(Guid versionId, VersionContentInput content, long rowVersion, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateByVersionAsync(versionId, cancellationToken) ?? throw PlaybookErrors.VersionNotFound();
        var version = await versions.GetAsync(versionId, withContent: true, tracked: true, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();

        if (!VersionPermissions.CanEdit(currentUser, version))
        {
            throw PlaybookErrors.Forbidden("Only the author of this Draft can change it.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (!version.IsDraft)
        {
            throw PlaybookErrors.VersionNotDraft();
        }

        if (rowVersion != version.RowVersion)
        {
            throw new ConcurrencyConflictException();
        }

        var context = await reader.Level1ContextAsync(playbook, version, content, cancellationToken);
        var result = validator.ValidateVersion(Level1Operation.Save, content, context);
        if (!result.IsValid)
        {
            throw new RequestValidationException(result.Errors);
        }

        var now = timeProvider.GetUtcNow();
        var tasks = VersionContentMapping.ToTaskContents(content, result.NormalizedParams);
        var changes = version.ReplaceContent(content.Become, content.GatherFacts, content.TargetGroupIds, tasks, now);
        versions.TrackAdded(changes);
        versions.MarkSaved(version, (uint)rowVersion);
        playbook.Touch(now);
        auditLog.Add(PlaybookAudit.Version(AuditActions.VersionDraftSaved, version, currentUser.Id, now, new JsonObject { ["taskCount"] = tasks.Count }));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            throw conflict;
        }

        return await reader.VersionAsync(version, playbook, cancellationToken);
    }
}

/// <summary><c>deleteDraft</c> (version author or Admin): not version 1, not in an archived playbook.</summary>
public sealed class DeleteDraftHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    // The DELETE branches of the version guard (api.md §6.2); the trigger checks the status first, like the precedence of §3.
    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.DeleteOfNonDraft, PlaybookTriggerCases.DeleteOfFirstVersion];

    public async Task HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateByVersionAsync(versionId, cancellationToken) ?? throw PlaybookErrors.VersionNotFound();
        var version = await versions.GetAsync(versionId, withContent: false, tracked: true, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();

        if (!VersionPermissions.CanDelete(currentUser, version))
        {
            throw PlaybookErrors.Forbidden("Only the author of this Draft or an Admin can discard it.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (!version.IsDraft)
        {
            throw PlaybookErrors.VersionNotDraft();
        }

        if (version.VersionNumber == 1)
        {
            throw PlaybookErrors.FirstVersionNotDeletable();
        }

        var now = timeProvider.GetUtcNow();
        versions.Remove(version);
        playbook.Touch(now);
        auditLog.Add(PlaybookAudit.Version(AuditActions.VersionDraftDeleted, version, currentUser.Id, now, new JsonObject { ["versionNumber"] = version.VersionNumber }));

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

/// <summary>
/// <c>previewVersionYaml</c>: YAML of an unsaved editor state; never writes. Level-1 problems (incl. the schema limits)
/// come back as <c>errors</c> with status 200 and the YAML omits every element that has one (ansible-integration.md §5.2).
/// </summary>
public sealed class PreviewVersionYamlHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    Level1Validator validator,
    PlaybookReader reader)
{
    public async Task<YamlPreviewDto> HandleAsync(Guid versionId, VersionContentInput content, CancellationToken cancellationToken)
    {
        var version = await versions.GetAsync(versionId, withContent: true, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        var playbook = await playbooks.GetAsync(version.PlaybookId, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();

        var context = await reader.Level1ContextAsync(playbook, version, content, cancellationToken);
        var result = validator.ValidateVersion(Level1Operation.Preview, content, context);
        return new YamlPreviewDto(result.Generated.Yaml, result.Errors);
    }
}

/// <summary>
/// <c>downloadVersionYaml</c>: the frozen YAML of a submitted version, the freshly generated YAML of a Draft (never fails).
/// Downloading an Approved version writes <c>version.downloaded</c> (api.md §8).
/// </summary>
public sealed class DownloadVersionYamlHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public async Task<VersionYamlFile> HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var version = await versions.GetAsync(versionId, withContent: true, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        var playbook = await playbooks.GetAsync(version.PlaybookId, cancellationToken) ?? throw PlaybookErrors.PlaybookNotFound();

        var yaml = version.GeneratedYaml ?? (await reader.GenerateStoredAsync(version, playbook, cancellationToken)).Yaml;
        var bytes = Utf8NoBom.GetBytes(yaml);

        if (version.Status == VersionStatus.Approved)
        {
            auditLog.Add(PlaybookAudit.Version(AuditActions.VersionDownloaded, version, currentUser.Id, timeProvider.GetUtcNow()));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new VersionYamlFile(bytes, DownloadFileName.For(playbook.Name, version.VersionNumber), DownloadFileName.Sha256Hex(bytes));
    }
}
