using Apm.Application.Features.Audit;
using Apm.Application.Features.Playbooks;
using Apm.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Persistence.Repositories;

internal sealed class AuditEventReader(AppDbContext db) : IAuditEventReader
{
    public async Task<(IReadOnlyList<AuditEventDto> Items, int TotalCount)> ListPageAsync(AuditEventQuery query, CancellationToken cancellationToken)
    {
        var events = db.AuditEvents.AsNoTracking();
        if (query.PlaybookId is { } playbookId)
        {
            events = events.Where(e => e.PlaybookId == playbookId);
        }

        if (query.VersionId is { } versionId)
        {
            events = events.Where(e => e.VersionId == versionId);
        }

        if (query.ActorId is { } actorId)
        {
            events = events.Where(e => e.ActorId == actorId);
        }

        if (query.Action is { } action)
        {
            events = events.Where(e => e.Action == action);
        }

        // Npgsql writes only UTC values to timestamptz; any other offset would throw.
        if (query.From?.ToUniversalTime() is { } from)
        {
            events = events.Where(e => e.OccurredAt >= from);
        }

        if (query.To?.ToUniversalTime() is { } to)
        {
            events = events.Where(e => e.OccurredAt < to);
        }

        var totalCount = await events.CountAsync(cancellationToken);
        var skip = (long)(query.Page - 1) * query.PageSize;
        if (skip >= totalCount)
        {
            // Out-of-range page → empty items, not an error.
            return ([], totalCount);
        }

        // Left join: a system event has no actor. Ties are broken by id so pages are stable (api.md §7).
        var rows = await (
                from auditEvent in events
                join user in db.Users.AsNoTracking() on auditEvent.ActorId equals user.Id into actors
                from actor in actors.DefaultIfEmpty()
                orderby auditEvent.OccurredAt descending, auditEvent.Id
                select new { Event = auditEvent, ActorName = actor == null ? null : actor.DisplayName })
            .Skip((int)skip)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(r => new AuditEventDto(
                r.Event.Id,
                r.Event.OccurredAt,
                r.Event.ActorId is { } id ? new UserRefDto(id, r.ActorName!) : null,
                r.Event.Action,
                r.Event.EntityType,
                r.Event.EntityId,
                r.Event.PlaybookId,
                r.Event.VersionId,
                r.Event.Details))
            .ToList();
        return (items, totalCount);
    }
}
