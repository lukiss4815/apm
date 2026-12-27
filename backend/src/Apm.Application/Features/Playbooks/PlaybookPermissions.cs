using Apm.Application.Common;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary><c>allowedActions</c> of a playbook (api.md §5, workflow.md §4). The handlers use the same predicates.</summary>
public static class PlaybookPermissions
{
    public const string Update = "Update";
    public const string Archive = "Archive";
    public const string CreateDraft = "CreateDraft";

    /// <summary>Rename / edit description / archive: the owner or an Admin.</summary>
    public static bool CanManage(ICurrentUser user, Playbook playbook) =>
        playbook.OwnerId == user.Id || user.HasRole(AppRoles.Admin);

    /// <summary>Any Author may create the next Draft of any playbook.</summary>
    public static bool CanCreateDraft(ICurrentUser user) => user.HasRole(AppRoles.Author);

    /// <summary>In the order of the contract enum <c>PlaybookAction</c>.</summary>
    public static IReadOnlyList<string> AllowedActions(ICurrentUser user, Playbook playbook, bool hasDraft, bool hasVersionInReview)
    {
        if (playbook.IsArchived)
        {
            return [];
        }

        var actions = new List<string>(3);
        if (CanManage(user, playbook))
        {
            actions.Add(Update);
            if (!hasVersionInReview)
            {
                actions.Add(Archive);
            }
        }

        if (CanCreateDraft(user) && !hasDraft)
        {
            actions.Add(CreateDraft);
        }

        return actions;
    }
}

/// <summary>
/// <c>allowedActions</c> of a version (api.md §5, workflow.md §4): Edit, Validate, Submit, Delete, Review and Download. The
/// handlers use the same predicates.
/// </summary>
public static class VersionPermissions
{
    public const string Edit = "Edit";
    public const string Validate = "Validate";
    public const string Submit = "Submit";
    public const string Delete = "Delete";
    public const string Review = "Review";
    public const string Download = "Download";

    public static bool IsVersionAuthor(ICurrentUser user, PlaybookVersion version) => version.CreatedBy == user.Id;

    /// <summary>Edit, validate and submit: the version author who (still) has the Author role.</summary>
    public static bool CanEdit(ICurrentUser user, PlaybookVersion version) =>
        IsVersionAuthor(user, version) && user.HasRole(AppRoles.Author);

    /// <summary>Validate: the same user rule as <see cref="CanEdit"/>.</summary>
    public static bool CanValidate(ICurrentUser user, PlaybookVersion version) => CanEdit(user, version);

    /// <summary>Submit: the same user rule as <see cref="CanEdit"/>.</summary>
    public static bool CanSubmit(ICurrentUser user, PlaybookVersion version) => CanEdit(user, version);

    /// <summary>Discard: the version author or an Admin.</summary>
    public static bool CanDelete(ICurrentUser user, PlaybookVersion version) =>
        IsVersionAuthor(user, version) || user.HasRole(AppRoles.Admin);

    /// <summary>Review: a Reviewer who is not the version author – Admin does not bypass either rule.</summary>
    public static bool CanReview(ICurrentUser user, PlaybookVersion version) =>
        user.HasRole(AppRoles.Reviewer) && !IsVersionAuthor(user, version);

    /// <summary>
    /// In the order of the contract enum <c>VersionAction</c>. <c>Submit</c> = as <c>Edit</c> ∧
    /// <paramref name="validationStatus"/> = <c>Passed</c> ∧ ≥ 1 task ∧ no archived target group. It never runs level 1
    /// (api.md §5), so a listed Submit can still end in 400.
    /// </summary>
    public static IReadOnlyList<string> AllowedActions(
        ICurrentUser user,
        PlaybookVersion version,
        Playbook playbook,
        string validationStatus,
        bool hasArchivedTargetGroup)
    {
        var actions = new List<string>(5);
        var editable = version.IsDraft && !playbook.IsArchived;
        if (editable && CanEdit(user, version))
        {
            actions.Add(Edit);
            actions.Add(Validate);
            if (validationStatus == ValidationStateCalculator.Passed && version.Tasks.Count > 0 && !hasArchivedTargetGroup)
            {
                actions.Add(Submit);
            }
        }

        if (editable && version.VersionNumber > 1 && CanDelete(user, version))
        {
            actions.Add(Delete);
        }

        // A playbook with a version InReview cannot be archived, so the archived check only mirrors the handler.
        if (version.Status == VersionStatus.InReview && !playbook.IsArchived && CanReview(user, version))
        {
            actions.Add(Review);
        }

        actions.Add(Download);
        return actions;
    }
}
