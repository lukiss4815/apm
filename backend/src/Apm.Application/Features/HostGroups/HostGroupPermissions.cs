using Apm.Application.Common;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.HostGroups;

/// <summary><c>allowedActions</c> of a host group (api.md §5, workflow.md §4): Update and Archive ⇔ Admin ∧ not archived.</summary>
public static class HostGroupPermissions
{
    public const string Update = "Update";
    public const string Archive = "Archive";

    public static bool IsAdmin(ICurrentUser user) => user.HasRole(AppRoles.Admin);

    /// <summary>Whether the user may change this group at all (the archived state is reported as 409 by the handlers).</summary>
    public static bool CanManage(ICurrentUser user) => IsAdmin(user);

    public static IReadOnlyList<string> AllowedActions(ICurrentUser user, HostGroup group) =>
        CanManage(user) && !group.IsArchived ? [Update, Archive] : [];
}
