using System.Text.Json.Nodes;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary>Error responses shared by the playbook and version handlers (api.md §3, §6).</summary>
internal static class PlaybookErrors
{
    public static AppException PlaybookNotFound() => new(ErrorCodes.NotFound, "The playbook does not exist.");

    public static AppException VersionNotFound() => new(ErrorCodes.NotFound, "The version does not exist.");

    public static AppException Forbidden(string message) => new(ErrorCodes.Forbidden, message);

    public static AppException PlaybookArchived() => new(ErrorCodes.PlaybookArchived, "The playbook is archived and read-only.");

    public static AppException VersionNotDraft() => new(ErrorCodes.VersionNotDraft, "Only a Draft can be changed or discarded.");

    public static AppException DraftAlreadyExists() =>
        new(ErrorCodes.DraftAlreadyExists, "The playbook already has a Draft. Continue it or discard it first.");

    public static AppException FirstVersionNotDeletable() =>
        new(ErrorCodes.FirstVersionNotDeletable, "Version 1 cannot be discarded; archive the playbook instead.");

    public static AppException HasVersionInReview() =>
        new(ErrorCodes.PlaybookHasVersionInReview, "The playbook has a version in review and cannot be archived now.");

    public static AppException HostGroupArchived() =>
        new(ErrorCodes.HostGroupArchived, "A target group of this Draft is archived. Remove it, validate again and submit.");

    public static AppException ValidationRequired() =>
        new(ErrorCodes.ValidationRequired, "Validate the current content successfully before submitting.");

    public static AppException SelfReviewForbidden() =>
        new(ErrorCodes.SelfReviewForbidden, "The author of a version cannot review it.");

    public static AppException VersionNotInReview() =>
        new(ErrorCodes.VersionNotInReview, "Only a version in review can be approved or rejected.");
}

/// <summary>
/// The trigger branches the playbook use cases can reach in a race (api.md §6.2 trigger table), each matched by function and
/// message start (texts of reference/schema.sql, checked by a test). Branches not listed – e.g. the role check of
/// <c>trg_playbook_versions_guard</c> – are not mapped and stay a 500.
/// </summary>
public static class PlaybookTriggerCases
{
    public static readonly TriggerCase GroupArchived = new(
        TriggerConflicts.PvtgGroupActive, "Host group is archived",
        ErrorCodes.HostGroupArchived, "A selected target group was archived in the meantime.");

    public static readonly TriggerCase VersionOfArchivedPlaybook = new(
        TriggerConflicts.PlaybookVersionsGuard, "Cannot create a version of an archived playbook",
        ErrorCodes.PlaybookArchived, "The playbook was archived in the meantime.");

    public static readonly TriggerCase ChildrenOfNonDraft = new(
        TriggerConflicts.DraftChildrenGuard, "Children of a version in status ",
        ErrorCodes.VersionNotDraft, "The version is no longer a Draft.");

    public static readonly TriggerCase UpdateOfNonDraft = new(
        TriggerConflicts.PlaybookVersionsGuard, "A version in status ",
        ErrorCodes.VersionNotDraft, "The version is no longer a Draft.");

    public static readonly TriggerCase DeleteOfNonDraft = new(
        TriggerConflicts.PlaybookVersionsGuard, "Only a Draft can be deleted",
        ErrorCodes.VersionNotDraft, "The version is no longer a Draft.");

    public static readonly TriggerCase DeleteOfFirstVersion = new(
        TriggerConflicts.PlaybookVersionsGuard, "Version 1 cannot be deleted",
        ErrorCodes.FirstVersionNotDeletable, "Version 1 cannot be discarded; archive the playbook instead.");

    public static readonly TriggerCase ArchiveWithVersionInReview = new(
        TriggerConflicts.PlaybooksGuard, "Cannot archive a playbook with a version in review",
        ErrorCodes.PlaybookHasVersionInReview, "A version of the playbook was submitted for review in the meantime.");

    // Submit (the Draft → InReview branch of the version guard): three messages, each with its own code (api.md §6.2).
    public static readonly TriggerCase SubmitOfArchivedPlaybook = new(
        TriggerConflicts.PlaybookVersionsGuard, "Cannot submit a version of an archived playbook",
        ErrorCodes.PlaybookArchived, "The playbook was archived in the meantime.");

    public static readonly TriggerCase SubmitWithoutTaskOrGroup = new(
        TriggerConflicts.PlaybookVersionsGuard, "A submitted version needs at least one task and one target group",
        ErrorCodes.ValidationRequired, "The Draft changed in the meantime; validate it again before submitting.");

    public static readonly TriggerCase SubmitWithoutValidation = new(
        TriggerConflicts.PlaybookVersionsGuard, "No successful validation (syntax-check and ansible-lint) for the current YAML",
        ErrorCodes.ValidationRequired, "The validation changed in the meantime; validate the current content again.");

    // Validate: storing a run for a version that is no longer a Draft. The same message covers "not the author", which the
    // handler rules out before (the author of a version never changes), so it maps to version_not_draft (api.md §6.2).
    public static readonly TriggerCase ValidationRunOfNonDraft = new(
        TriggerConflicts.ValidationRunsCheck, "Only the author can validate a Draft",
        ErrorCodes.VersionNotDraft, "The version is no longer a Draft.");

    // Review: only the status branch. The self-review branch cannot be reached (the author of a version never changes and the
    // handler checks it), and the role branch is not in the table of api.md §6.2.
    public static readonly TriggerCase ReviewOfVersionNotInReview = new(
        TriggerConflicts.ReviewsCheck, "Only a version in review can be reviewed",
        ErrorCodes.VersionNotInReview, "The version was reviewed by someone else in the meantime.");

    public static IReadOnlyList<TriggerCase> All { get; } =
    [
        GroupArchived, VersionOfArchivedPlaybook, ChildrenOfNonDraft, UpdateOfNonDraft, DeleteOfNonDraft, DeleteOfFirstVersion,
        ArchiveWithVersionInReview, SubmitOfArchivedPlaybook, SubmitWithoutTaskOrGroup, SubmitWithoutValidation,
        ValidationRunOfNonDraft, ReviewOfVersionNotInReview,
    ];
}

/// <summary>Audit events of the playbook and version operations (workflow.md §7); playbook_id / version_id always filled.</summary>
internal static class PlaybookAudit
{
    public static AuditEvent Playbook(string action, Playbook playbook, Guid actorId, DateTimeOffset now, JsonObject? details = null) =>
        AuditEvent.Create(now, actorId, action, AuditEntityTypes.Playbook, playbook.Id.ToString(), details, playbookId: playbook.Id);

    public static AuditEvent Version(string action, PlaybookVersion version, Guid actorId, DateTimeOffset now, JsonObject? details = null) =>
        AuditEvent.Create(
            now,
            actorId,
            action,
            AuditEntityTypes.Version,
            version.Id.ToString(),
            details,
            playbookId: version.PlaybookId,
            versionId: version.Id);

    public static AuditEvent DraftCreated(PlaybookVersion version, Guid actorId, DateTimeOffset now) =>
        Version(AuditActions.VersionDraftCreated, version, actorId, now, new JsonObject
        {
            ["versionNumber"] = version.VersionNumber,
            ["parentVersionId"] = version.ParentVersionId?.ToString(),
        });
}

/// <summary>Converts the validated request content into the domain's task content.</summary>
internal static class VersionContentMapping
{
    /// <summary>Tasks after level 1, with the normalized params (what a save stores, ansible-integration.md §4.2).</summary>
    public static IReadOnlyList<TaskContent> ToTaskContents(VersionContentInput content, IReadOnlyList<JsonObject> normalizedParams) =>
        content.Tasks.Select((t, i) => new TaskContent(
                t.Id,
                t.Name,
                t.ModuleFqcn,
                normalizedParams[i],
                t.Condition is { } c ? new TaskCondition(c.Fact, c.Operator, c.Value) : null,
                t.Become,
                t.ChangedWhen))
            .ToList();
}
