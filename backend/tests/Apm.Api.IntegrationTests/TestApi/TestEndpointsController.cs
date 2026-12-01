using System.ComponentModel.DataAnnotations;
using Apm.Api.Auth;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Apm.Api.IntegrationTests.TestApi;

/// <summary>
/// Test-only endpoints, registered as an application part in the integration test host only (B1 has no other endpoints).
/// They exercise the production pipeline: model binding, policies, the exception handler and the role snapshot.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/_test")]
public sealed class TestEndpointsController : ControllerBase
{
    [HttpPost("body")]
    public IActionResult Body([FromBody] TestBody request) => Ok(new { name = request.Name, tasks = request.Tasks?.Count ?? 0 });

    [HttpGet("admin")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    public IActionResult AdminOnly() => Ok(new { ok = true });

    [HttpGet("throw")]
    public IActionResult Throw() => throw new InvalidOperationException("secret internal detail: Host=db;Password=hunter2");

    /// <summary>An application error with a contract code: mapped to its status with the message as detail.</summary>
    [HttpGet("app-error")]
    public IActionResult AppError() => throw new AppException(ErrorCodes.PlaybookArchived, "The playbook is archived.");

    /// <summary>An application error with a code that is NOT in the contract: must become 500 internal_error.</summary>
    [HttpGet("app-error-unknown")]
    public IActionResult AppErrorUnknown() => throw new AppException("playbook_locked", "internal lock detail: row 42 held by pid 7");

    /// <summary>What the unit of work throws for a CHECK violation: must become 500 internal_error (api.md §6.2).</summary>
    [HttpGet("check-violation")]
    public IActionResult CheckViolation() => throw new DatabaseCheckViolationException("playbooks_name_not_blank");

    /// <summary>A trigger error no use case mapped: must become 500 internal_error.</summary>
    [HttpGet("trigger-unmapped")]
    public IActionResult TriggerUnmapped() => throw new DatabaseTriggerException("trg_immutable_row");

    /// <summary>What the database triggers see for the current user in this request (apm_has_role on users.roles).</summary>
    [HttpGet("role-snapshot")]
    public async Task<IActionResult> RoleSnapshot([FromServices] AppDbContext db, [FromServices] ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var id = currentUser.Id;
        var reviewer = await db.Database
            .SqlQuery<bool>($"SELECT apm_has_role({id}, 'Reviewer') AS \"Value\"")
            .SingleAsync(cancellationToken);
        return Ok(new { userId = id, roles = currentUser.Roles, dbHasReviewer = reviewer });
    }
}

public sealed class TestBody
{
    [Required]
    [MaxLength(20)]
    public string? Name { get; set; }

    public List<TestTask>? Tasks { get; set; }
}

public sealed class TestTask
{
    [Required]
    public string? Name { get; set; }

    public int Position { get; set; }
}
