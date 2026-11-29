using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Application.Features.HostGroups;

/// <summary>Schema <c>HostGroup</c> of the contract.</summary>
public sealed record HostGroupDto(Guid Id, string Name, string? Description, bool IsArchived, IReadOnlyList<string> AllowedActions)
{
    public static HostGroupDto From(HostGroup group, ICurrentUser user) =>
        new(group.Id, group.Name, group.Description, group.IsArchived, HostGroupPermissions.AllowedActions(user, group));
}
