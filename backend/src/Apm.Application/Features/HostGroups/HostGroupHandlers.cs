using System.Text.Json.Nodes;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.HostGroups;

/// <summary><c>listHostGroups</c>: sorted by name; archived groups only on request.</summary>
public sealed class ListHostGroupsHandler(IHostGroupRepository groups, ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<HostGroupDto>> HandleAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        var list = await groups.ListAsync(includeArchived, cancellationToken);
        return list.Select(g => HostGroupDto.From(g, currentUser)).ToList();
    }
}

/// <summary><c>createHostGroup</c> (Admin). The name is immutable afterwards.</summary>
public sealed class CreateHostGroupHandler(
    IHostGroupRepository groups,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public const string NameUniqueIndex = "host_groups_name_uq";

    public async Task<HostGroupDto> HandleAsync(string name, string? description, CancellationToken cancellationToken)
    {
        HostGroupGuard.EnsureCanManage(currentUser);

        var error = HostGroupName.Validate(name);
        if (error is not null)
        {
            throw new RequestValidationException("name", error);
        }

        if (await groups.NameExistsAsync(name, cancellationToken))
        {
            throw NameTaken(name);
        }

        var now = timeProvider.GetUtcNow();
        var group = HostGroup.Create(name, description, currentUser.Id, now);
        groups.Add(group);
        auditLog.Add(HostGroupAudit.Event(AuditActions.HostGroupCreated, group, currentUser.Id, now));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == NameUniqueIndex)
        {
            // A concurrent create with the same name committed first (api.md §6).
            throw NameTaken(name);
        }

        return HostGroupDto.From(group, currentUser);
    }

    private static AppException NameTaken(string name) =>
        new(ErrorCodes.HostGroupNameTaken, $"A host group named '{name}' already exists.");
}

/// <summary><c>updateHostGroup</c> (Admin): description only; an archived group → 409; the current value → no change, no event.</summary>
public sealed class UpdateHostGroupHandler(
    IHostGroupRepository groups,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public async Task<HostGroupDto> HandleAsync(Guid id, string? description, CancellationToken cancellationToken)
    {
        HostGroupGuard.EnsureCanManage(currentUser);

        // The row stays locked until commit, so a concurrent archive is either seen here (409) or waits for this update.
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var group = await HostGroupGuard.FindActiveAsync(groups, id, cancellationToken);

        // Sending the current description changes nothing: no write, no updated_at change, no audit event.
        var now = timeProvider.GetUtcNow();
        if (group.UpdateDescription(description, now))
        {
            auditLog.Add(HostGroupAudit.Event(AuditActions.HostGroupUpdated, group, currentUser.Id, now));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return HostGroupDto.From(group, currentUser);
    }
}

/// <summary><c>archiveHostGroup</c> (Admin): existing versions keep the group; it can no longer be selected.</summary>
public sealed class ArchiveHostGroupHandler(
    IHostGroupRepository groups,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public async Task HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        HostGroupGuard.EnsureCanManage(currentUser);

        // The row stays locked until commit: of two concurrent archives the second one sees the archived group (409).
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var group = await HostGroupGuard.FindActiveAsync(groups, id, cancellationToken);

        var now = timeProvider.GetUtcNow();
        group.Archive(now);
        auditLog.Add(HostGroupAudit.Event(AuditActions.HostGroupArchived, group, currentUser.Id, now));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// Development seeding (database.md §9): inserts the missing groups among web, database and monitoring (archived ones count
/// as existing), created by the system user, with one <c>host_group.created</c> event each (<c>actor_id NULL</c>).
/// </summary>
public sealed class SeedHostGroupsHandler(IHostGroupRepository groups, IAuditLog auditLog, IUnitOfWork unitOfWork, TimeProvider timeProvider)
{
    public static IReadOnlyList<(string Name, string Description)> Seed { get; } =
    [
        ("web", "Web servers"),
        ("database", "Database servers"),
        ("monitoring", "Monitoring servers"),
    ];

    /// <summary>Returns the names of the inserted groups (empty when all existed).</summary>
    public async Task<IReadOnlyList<string>> HandleAsync(CancellationToken cancellationToken)
    {
        var existing = (await groups.GetExistingNamesAsync(Seed.Select(s => s.Name).ToList(), cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var now = timeProvider.GetUtcNow();
        var inserted = new List<string>();

        foreach (var (name, description) in Seed.Where(s => !existing.Contains(s.Name)))
        {
            var group = HostGroup.Create(name, description, SystemUser.Id, now);
            groups.Add(group);
            auditLog.Add(HostGroupAudit.Event(AuditActions.HostGroupCreated, group, actorId: null, now));
            inserted.Add(name);
        }

        if (inserted.Count > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return inserted;
    }
}

internal static class HostGroupGuard
{
    public static void EnsureCanManage(ICurrentUser user)
    {
        if (!HostGroupPermissions.CanManage(user))
        {
            throw new AppException(ErrorCodes.Forbidden, "Only an Admin can manage host groups.");
        }
    }

    /// <summary>404 when the group does not exist, 409 <c>host_group_archived</c> when it is archived (api.md §3 order).</summary>
    public static async Task<HostGroup> FindActiveAsync(IHostGroupRepository groups, Guid id, CancellationToken cancellationToken)
    {
        var group = await groups.FindForUpdateAsync(id, cancellationToken)
                    ?? throw new AppException(ErrorCodes.NotFound, "The host group does not exist.");
        if (group.IsArchived)
        {
            throw new AppException(ErrorCodes.HostGroupArchived, $"The host group '{group.Name}' is archived.");
        }

        return group;
    }
}

internal static class HostGroupAudit
{
    /// <summary><c>host_group.*</c> events: entity host_group / id, details <c>{name}</c> (workflow.md §7).</summary>
    public static AuditEvent Event(string action, HostGroup group, Guid? actorId, DateTimeOffset now) =>
        AuditEvent.Create(now, actorId, action, AuditEntityTypes.HostGroup, group.Id.ToString(), new JsonObject { ["name"] = group.Name });
}
