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
/// <c>allowedActions</c> of a version (api.md §5, workflow.md §4). B3 computes Edit, Delete and Download; Validate and Submit
/// come in B4, Review in B5. The handlers use the same predicates.
/// </summary>
public static class VersionPermissions
{
    public const string Edit = "Edit";
    public const string Delete = "Delete";
    public const string Download = "Download";

    public static bool IsVersionAuthor(ICurrentUser user, PlaybookVersion version) => version.CreatedBy == user.Id;

    /// <summary>Edit (and later validate/submit): the version author who (still) has the Author role.</summary>
    public static bool CanEdit(ICurrentUser user, PlaybookVersion version) =>
        IsVersionAuthor(user, version) && user.HasRole(AppRoles.Author);

    /// <summary>Discard: the version author or an Admin.</summary>
    public static bool CanDelete(ICurrentUser user, PlaybookVersion version) =>
        IsVersionAuthor(user, version) || user.HasRole(AppRoles.Admin);

    /// <summary>In the order of the contract enum <c>VersionAction</c>.</summary>
    public static IReadOnlyList<string> AllowedActions(ICurrentUser user, PlaybookVersion version, Playbook playbook)
    {
        var actions = new List<string>(3);
        var editable = version.IsDraft && !playbook.IsArchived;
        if (editable && CanEdit(user, version))
        {
            actions.Add(Edit);
        }

        if (editable && version.VersionNumber > 1 && CanDelete(user, version))
        {
            actions.Add(Delete);
        }

        actions.Add(Download);
        return actions;
    }
}
