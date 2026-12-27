using System.Text.Json.Nodes;
using Apm.Application.Common;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Apm.Domain;

namespace Apm.Application.Features.Audit;

/// <summary>Schema <c>AuditEvent</c>; <c>actor</c> <c>null</c> = system.</summary>
public sealed record AuditEventDto(
    Guid Id,
    DateTimeOffset OccurredAt,
    UserRefDto? Actor,
    string Action,
    string EntityType,
    string EntityId,
    Guid? PlaybookId,
    Guid? VersionId,
    JsonObject Details);

/// <summary>Schema <c>AuditEventPage</c>.</summary>
public sealed record AuditEventPageDto(IReadOnlyList<AuditEventDto> Items, int Page, int PageSize, int TotalCount);

/// <summary>
/// Query of <c>listAuditEvents</c>; single values already checked by model binding (api.md §3 step 2). Filters are combined
/// with AND; <paramref name="From"/> is inclusive, <paramref name="To"/> exclusive.
/// </summary>
public sealed record AuditEventQuery(
    Guid? PlaybookId,
    Guid? VersionId,
    Guid? ActorId,
    string? Action,
    DateTimeOffset? From,
    DateTimeOffset? To,
    int Page,
    int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}

/// <summary>
/// <c>listAuditEvents</c>: an Admin reads the whole log, everyone else only the history of one playbook (workflow.md §4).
/// </summary>
public sealed class ListAuditEventsHandler(IAuditEventReader events, ICurrentUser currentUser)
{
    public async Task<AuditEventPageDto> HandleAsync(AuditEventQuery query, CancellationToken cancellationToken)
    {
        // An invalid query value (step 2) wins over the role rule (step 4, api.md §3).
        if (query.From > query.To)
        {
            throw new RequestValidationException("to", "to must not be earlier than from.");
        }

        if (query.PlaybookId is null && !currentUser.HasRole(AppRoles.Admin))
        {
            throw new AppException(ErrorCodes.Forbidden, "Only an Admin can read the audit log without a playbookId.");
        }

        var (items, totalCount) = await events.ListPageAsync(query, cancellationToken);
        return new AuditEventPageDto(items, query.Page, query.PageSize, totalCount);
    }
}
