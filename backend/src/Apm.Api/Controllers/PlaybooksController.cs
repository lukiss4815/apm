using System.ComponentModel.DataAnnotations;
using Apm.Api.Auth;
using Apm.Api.Validation;
using Apm.Application.Features.Playbooks;
using Apm.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>Playbooks and their version history (api.md §2). Resource rules (owner, Admin) are checked by the handlers.</summary>
[ApiController]
[Authorize]
[Route("api/v1/playbooks")]
[Tags("Playbooks")]
public sealed class PlaybooksController : ControllerBase
{
    /// <summary>Paged list; query values are checked here (api.md §3 step 2: invalid query values → 400).</summary>
    [HttpGet(Name = "listPlaybooks")]
    [ProducesResponseType<PlaybookPageDto>(StatusCodes.Status200OK)]
    public Task<PlaybookPageDto> List(
        [FromServices] ListPlaybooksHandler handler,
        CancellationToken cancellationToken,
        [FromQuery, MaxLength(PlaybookListQuery.MaxSearchLength, ErrorMessage = "search must be at most 100 characters.")]
        [NoControlCharacters(ErrorMessage = "search must not contain control characters.")]
        string? search = null,
        [FromQuery, AllowedValues(null, "Draft", "InReview", "Approved", "Rejected", ErrorMessage = "status must be one of: Draft, InReview, Approved, Rejected.")]
        string? status = null,
        [FromQuery] bool includeArchived = false,
        [FromQuery, Range(1, int.MaxValue, ErrorMessage = "page must be at least 1.")]
        int page = 1,
        [FromQuery, Range(1, PlaybookListQuery.MaxPageSize, ErrorMessage = "pageSize must be between 1 and 100.")]
        int pageSize = PlaybookListQuery.DefaultPageSize,
        [FromQuery, AllowedValues(null, "updatedAt_desc", "updatedAt_asc", "name_asc", "name_desc", ErrorMessage = "sort must be one of: updatedAt_desc, updatedAt_asc, name_asc, name_desc.")]
        string? sort = null)
    {
        var query = new PlaybookListQuery(
            string.IsNullOrEmpty(search) ? null : search,
            status is null ? null : Enum.Parse<VersionStatus>(status),
            includeArchived,
            page,
            pageSize,
            sort is null ? PlaybookSort.UpdatedAtDesc : PlaybookListQuery.SortValues[sort]);
        return handler.HandleAsync(query, cancellationToken);
    }

    /// <summary>Creates the playbook and version 1 (Draft); <c>Location</c> = the playbook, <c>draftVersionId</c> = the Draft.</summary>
    [HttpPost(Name = "createPlaybook")]
    [Authorize(Policy = AuthPolicies.RequireAuthor)]
    [ProducesResponseType<PlaybookDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        [FromBody] PlaybookCreateRequest request,
        [FromServices] CreatePlaybookHandler handler,
        CancellationToken cancellationToken)
    {
        var playbook = await handler.HandleAsync(request.ToInput(), cancellationToken);
        return Created($"/api/v1/playbooks/{playbook.Id}", playbook);
    }

    [HttpGet("{playbookId:guid}", Name = "getPlaybook")]
    [ProducesResponseType<PlaybookDto>(StatusCodes.Status200OK)]
    public Task<PlaybookDto> Get(Guid playbookId, [FromServices] GetPlaybookHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(playbookId, cancellationToken);

    /// <summary>Name and description (owner or Admin).</summary>
    [HttpPut("{playbookId:guid}", Name = "updatePlaybook")]
    [ProducesResponseType<PlaybookDto>(StatusCodes.Status200OK)]
    public Task<PlaybookDto> Update(
        Guid playbookId,
        [FromBody] PlaybookUpdateRequest request,
        [FromServices] UpdatePlaybookHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(playbookId, request.ToInput(), cancellationToken);

    /// <summary>Archive (owner or Admin); irreversible.</summary>
    [HttpDelete("{playbookId:guid}", Name = "archivePlaybook")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Archive(Guid playbookId, [FromServices] ArchivePlaybookHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(playbookId, cancellationToken);
        return NoContent();
    }

    /// <summary>Version history, newest first.</summary>
    [HttpGet("{playbookId:guid}/versions", Name = "listVersions")]
    [Tags("Versions")]
    [ProducesResponseType<IReadOnlyList<VersionSummaryDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<VersionSummaryDto>> ListVersions(
        Guid playbookId,
        [FromServices] ListVersionsHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(playbookId, cancellationToken);

    /// <summary>New Draft as a copy of the latest version (Author); <c>Location</c> = the Draft.</summary>
    [HttpPost("{playbookId:guid}/versions", Name = "createDraft")]
    [Tags("Versions")]
    [Authorize(Policy = AuthPolicies.RequireAuthor)]
    [ProducesResponseType<PlaybookVersionDto>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateDraft(Guid playbookId, [FromServices] CreateDraftHandler handler, CancellationToken cancellationToken)
    {
        var draft = await handler.HandleAsync(playbookId, cancellationToken);
        return Created($"/api/v1/versions/{draft.Id}", draft);
    }
}
