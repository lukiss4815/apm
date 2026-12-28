using System.ComponentModel.DataAnnotations;
using Apm.Api.Auth;
using Apm.Application.Features.HostGroups;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>Schema <c>HostGroupCreate</c>.</summary>
public sealed class HostGroupCreateRequest
{
    [Required(ErrorMessage = "The name is required.")]
    [RegularExpression(
        HostGroupName.Pattern,
        ErrorMessage = "The name must start with a lowercase letter and contain only lowercase letters, digits and '_' (at most 63 characters).")]
    public string? Name { get; set; }

    [HostGroupDescription]
    public string? Description { get; set; }
}

/// <summary>Schema <c>HostGroupUpdate</c>: only the description; unknown properties (including <c>name</c>) are ignored.</summary>
public sealed class HostGroupUpdateRequest
{
    [HostGroupDescription]
    public string? Description { get; set; }
}

/// <summary>
/// The description rules of <see cref="TextRules.CheckHostGroupDescription"/> as a model-binding attribute: host group
/// bodies keep their limits at step 2 of api.md §3 (D-14).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class HostGroupDescriptionAttribute : ValidationAttribute
{
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
        TextRules.CheckHostGroupDescription((string?)value) is { } error ? new ValidationResult(error) : ValidationResult.Success;
}

[ApiController]
[Authorize]
[Route("api/v1/host-groups")]
[Tags("HostGroups")]
public sealed class HostGroupsController : ControllerBase
{
    /// <summary>Sorted by name; the only way to read host groups (there is no GET per group).</summary>
    [HttpGet(Name = "listHostGroups")]
    [ProducesResponseType<IReadOnlyList<HostGroupDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<HostGroupDto>> List(
        [FromServices] ListHostGroupsHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] bool includeArchived = false)
        => handler.HandleAsync(includeArchived, cancellationToken);

    [HttpPost(Name = "createHostGroup")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    [ProducesResponseType<HostGroupDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] HostGroupCreateRequest request,
        [FromServices] CreateHostGroupHandler handler,
        CancellationToken cancellationToken)
    {
        var group = await handler.HandleAsync(request.Name!, request.Description, cancellationToken);
        return Created($"/api/v1/host-groups/{group.Id}", group);
    }

    [HttpPut("{groupId:guid}", Name = "updateHostGroup")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    [ProducesResponseType<HostGroupDto>(StatusCodes.Status200OK)]
    public Task<HostGroupDto> Update(
        Guid groupId,
        [FromBody] HostGroupUpdateRequest request,
        [FromServices] UpdateHostGroupHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(groupId, request.Description, cancellationToken);

    [HttpDelete("{groupId:guid}", Name = "archiveHostGroup")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Archive(Guid groupId, [FromServices] ArchiveHostGroupHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(groupId, cancellationToken);
        return NoContent();
    }
}
