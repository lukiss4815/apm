using System.Text.Json.Nodes;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary><c>listValidations</c>: the validation history of a version, newest first (any role).</summary>
public sealed class ListValidationsHandler(IPlaybookVersionRepository versions, IValidationRunRepository runs)
{
    public async Task<IReadOnlyList<ValidationRunDto>> HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        _ = await versions.GetAsync(versionId, withContent: false, tracked: false, cancellationToken)
            ?? throw PlaybookErrors.VersionNotFound();
        return (await runs.ListAsync(versionId, cancellationToken)).Select(ValidationRunMapping.ToDto).ToList();
    }
}

/// <summary>
/// <c>validateVersion</c> (version author with the Author role), synchronous levels 1–3 (ansible-integration.md §6):
/// <list type="number">
/// <item>Checks and level 1 (incl. ≥ 1 target group) on the stored Draft, then the YAML generated from it – without a lock
/// and without a transaction, because the tooling call takes seconds.</item>
/// <item>The tooling call. A failure, timeout or overload throws 503: nothing is stored, no audit event.</item>
/// <item>One storage transaction (all or nothing, §6.3, database.md §6): lock the playbook row, re-read the version
/// (gone → 404, archived → 409 <c>playbook_archived</c>, no longer a Draft → 409 <c>version_not_draft</c>), then store
/// the runs with one <c>created_at</c> and the audit event <c>version.validated</c>.</item>
/// </list>
/// </summary>
public sealed class ValidateVersionHandler(
    IPlaybookRepository playbooks,
    IPlaybookVersionRepository versions,
    IValidationRunRepository runs,
    IAnsibleTooling tooling,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    Level1Validator validator,
    PlaybookReader reader,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    private static readonly TriggerCase[] Triggers = [PlaybookTriggerCases.ValidationRunOfNonDraft];

    public async Task<ValidationResultDto> HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        // 1. Checks, level 1 and the YAML of the stored Draft (no lock held).
        var version = await versions.GetAsync(versionId, withContent: true, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        var playbook = await playbooks.GetAsync(version.PlaybookId, cancellationToken) ?? throw PlaybookErrors.VersionNotFound();
        EnsureMayValidate(version, playbook);

        var content = StoredContent.From(version);
        var context = await reader.Level1ContextAsync(playbook, version, content, cancellationToken);
        var level1 = validator.ValidateVersion(Level1Operation.Validate, content, context);
        if (!level1.IsValid)
        {
            throw new RequestValidationException(level1.Errors);
        }

        // The same generation as ValidationState, download and submit, so the stored hash is the one they compare.
        var generated = await reader.GenerateStoredAsync(version, playbook, cancellationToken);
        var groupNames = version.OrderedGroupIds.Select(id => context.Groups[id].Name).ToList();

        // 2. Tooling (throws ansible_service_unavailable / ansible_service_timeout; nothing has been written yet).
        var result = await tooling.ValidateAsync(generated.Yaml, groupNames, cancellationToken);

        // 3. Storage, all or nothing, after locking the playbook row and re-reading the version.
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var lockedPlaybook = await playbooks.FindForUpdateByVersionAsync(versionId, cancellationToken)
                             ?? throw PlaybookErrors.VersionNotFound();
        var current = await versions.GetAsync(versionId, withContent: true, tracked: false, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();
        if (lockedPlaybook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (!current.IsDraft)
        {
            throw PlaybookErrors.VersionNotDraft();
        }

        // One created_at per request (§6.3), in the precision PostgreSQL stores, so the response equals the history.
        var createdAt = TruncateToMicroseconds(timeProvider.GetUtcNow());
        var stored = new List<ValidationRun>(2)
        {
            NewRun(current.Id, ValidationTool.SyntaxCheck, result.AnsibleCore, result.SyntaxCheck, generated, createdAt),
        };
        if (result.Lint is { } lint)
        {
            stored.Add(NewRun(current.Id, ValidationTool.AnsibleLint, result.AnsibleLint, lint, generated, createdAt));
        }

        stored.ForEach(runs.Add);
        auditLog.Add(PlaybookAudit.Version(AuditActions.VersionValidated, current, currentUser.Id, createdAt, new JsonObject
        {
            ["yamlSha256"] = generated.Sha256,
            ["syntaxCheck"] = result.SyntaxCheck.Success,
            ["ansibleLint"] = result.Lint?.Success,
        }));

        ValidationStateDto state;
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);

            // §6.5 on the content as it is now (a save may have happened during the tooling call: then Outdated).
            state = await reader.ValidationAsync(current, lockedPlaybook, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DatabaseTriggerException ex) when (TriggerConflicts.Map(ex, Triggers) is { } conflict)
        {
            throw conflict;
        }

        return new ValidationResultDto(state, stored.Select(ValidationRunMapping.ToDto).ToList());
    }

    private void EnsureMayValidate(PlaybookVersion version, Playbook playbook)
    {
        if (!VersionPermissions.CanValidate(currentUser, version))
        {
            throw PlaybookErrors.Forbidden("Only the author of this Draft can validate it.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (!version.IsDraft)
        {
            throw PlaybookErrors.VersionNotDraft();
        }
    }

    private ValidationRun NewRun(
        Guid versionId,
        ValidationTool tool,
        string toolVersion,
        ToolRunResult run,
        GeneratedPlaybook generated,
        DateTimeOffset createdAt) =>
        ValidationRun.Create(
            versionId,
            tool,
            toolVersion,
            run.Success,
            ValidationRunMapping.ToJson(run.Issues.Select(i => ValidationIssueMapper.Map(i, tool, generated.Tasks))),
            run.Output,
            generated.Sha256,
            run.DurationMs,
            currentUser.Id,
            createdAt);

    internal static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        new(value.Ticks - (value.Ticks % TimeSpan.TicksPerMicrosecond), value.Offset);
}

/// <summary>
/// <c>submitVersion</c> (version author with the Author role): Draft → InReview. Order of checks (api.md §3): 404 → 403 →
/// 409 (<c>playbook_archived</c> &gt; <c>version_not_draft</c>) → level 1 (400; ≥ 1 task and ≥ 1 target group) → 409
/// <c>host_group_archived</c> → 409 <c>validation_required</c> unless the state of the regenerated YAML is Passed (§5.3).
/// Freezes <c>generated_yaml</c> and <c>submitted_at</c>; the submit trigger re-checks the hash of exactly that text.
/// </summary>
public sealed class SubmitVersionHandler(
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
    private static readonly TriggerCase[] Triggers =
    [
        PlaybookTriggerCases.SubmitOfArchivedPlaybook, PlaybookTriggerCases.SubmitWithoutTaskOrGroup,
        PlaybookTriggerCases.SubmitWithoutValidation, PlaybookTriggerCases.UpdateOfNonDraft,
    ];

    public async Task<PlaybookVersionDto> HandleAsync(Guid versionId, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var playbook = await playbooks.FindForUpdateByVersionAsync(versionId, cancellationToken) ?? throw PlaybookErrors.VersionNotFound();
        var version = await versions.GetAsync(versionId, withContent: true, tracked: true, cancellationToken)
                      ?? throw PlaybookErrors.VersionNotFound();

        if (!VersionPermissions.CanSubmit(currentUser, version))
        {
            throw PlaybookErrors.Forbidden("Only the author of this Draft can submit it.");
        }

        if (playbook.IsArchived)
        {
            throw PlaybookErrors.PlaybookArchived();
        }

        if (!version.IsDraft)
        {
            throw PlaybookErrors.VersionNotDraft();
        }

        var content = StoredContent.From(version);
        var context = await reader.Level1ContextAsync(playbook, version, content, cancellationToken);
        var level1 = validator.ValidateVersion(Level1Operation.Submit, content, context);
        if (!level1.IsValid)
        {
            throw new RequestValidationException(level1.Errors);
        }

        // Level 1 accepts archived groups the Draft already has; submit does not (workflow.md §5). The groups are read
        // FOR SHARE: an archive in progress is waited for and seen, a later one waits until this submit has committed
        // (the submit trigger does not check group status).
        var lockedGroups = await hostGroups.GetByIdsForShareAsync(version.OrderedGroupIds, cancellationToken);
        if (lockedGroups.Values.Any(group => group.IsArchived))
        {
            throw PlaybookErrors.HostGroupArchived();
        }

        var generated = await reader.GenerateStoredAsync(version, playbook, cancellationToken);
        var (syntaxCheck, lint) = await versions.GetLatestRunsAsync(version.Id, cancellationToken);
        if (ValidationStateCalculator.Compute(syntaxCheck, lint, () => generated.Sha256).Status != ValidationStateCalculator.Passed)
        {
            throw PlaybookErrors.ValidationRequired();
        }

        var now = timeProvider.GetUtcNow();
        version.Submit(generated.Yaml, now);
        playbook.Touch(now);
        auditLog.Add(PlaybookAudit.Version(AuditActions.VersionSubmitted, version, currentUser.Id, now, new JsonObject
        {
            ["yamlSha256"] = generated.Sha256,
        }));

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
