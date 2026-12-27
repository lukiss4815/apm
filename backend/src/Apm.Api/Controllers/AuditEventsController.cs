using System.ComponentModel.DataAnnotations;
using Apm.Api.Validation;
using Apm.Application.Features.Audit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>The audit log (api.md §2, §7). Which events the caller may read is decided by the handler.</summary>
[ApiController]
[Authorize]
[Route("api/v1/audit-events")]
[Tags("Audit")]
public sealed class AuditEventsController : ControllerBase
{
    /// <summary>Paged, newest first; query values are checked here (api.md §3 step 2: invalid query values → 400).</summary>
    [HttpGet(Name = "listAuditEvents")]
    [ProducesResponseType<AuditEventPageDto>(StatusCodes.Status200OK)]
    public Task<AuditEventPageDto> List(
        [FromServices] ListAuditEventsHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] Guid? playbookId = null,
        [FromQuery] Guid? versionId = null,
        [FromQuery] Guid? actorId = null,
        [FromQuery, AuditAction(ErrorMessage = "action must be one of the audit actions, e.g. version.approved.")]
        string? action = null,
        [FromQuery, Rfc3339DateTime(ErrorMessage = "from must be a date-time with an offset, e.g. 2026-11-10T07:30:00Z.")]
        string? from = null,
        [FromQuery, Rfc3339DateTime(ErrorMessage = "to must be a date-time with an offset, e.g. 2026-11-10T07:30:00Z.")]
        string? to = null,
        [FromQuery, Range(1, int.MaxValue, ErrorMessage = "page must be at least 1.")]
        int page = 1,
        [FromQuery, Range(1, AuditEventQuery.MaxPageSize, ErrorMessage = "pageSize must be between 1 and 100.")]
        int pageSize = AuditEventQuery.DefaultPageSize)
    {
        var query = new AuditEventQuery(
            playbookId,
            versionId,
            actorId,
            action,
            Rfc3339DateTimeAttribute.Parse(from),
            Rfc3339DateTimeAttribute.Parse(to),
            page,
            pageSize);
        return handler.HandleAsync(query, cancellationToken);
    }
}
