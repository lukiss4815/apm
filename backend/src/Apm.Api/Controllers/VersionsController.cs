using Apm.Api.Auth;
using Apm.Api.RateLimiting;
using Apm.Application.Features.Playbooks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Apm.Api.Controllers;

/// <summary>
/// One version: read, save, discard, preview, download, validation history, validate and submit (api.md §2). Resource rules
/// are checked by the handlers.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/versions")]
[Tags("Versions")]
public sealed class VersionsController : ControllerBase
{
    public const string ContentSha256Header = "X-Content-Sha256";
    public const string YamlContentType = "application/yaml; charset=utf-8";

    [HttpGet("{versionId:guid}", Name = "getVersion")]
    [ProducesResponseType<PlaybookVersionDto>(StatusCodes.Status200OK)]
    public Task<PlaybookVersionDto> Get(Guid versionId, [FromServices] GetVersionHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, cancellationToken);

    /// <summary>Save a Draft (version author with the Author role): full replace; a stale rowVersion is rejected first.</summary>
    [HttpPut("{versionId:guid}", Name = "updateDraft")]
    [Authorize(Policy = AuthPolicies.RequireAuthor)]
    [ProducesResponseType<PlaybookVersionDto>(StatusCodes.Status200OK)]
    public Task<PlaybookVersionDto> Update(
        Guid versionId,
        [FromBody] VersionUpdateRequest request,
        [FromServices] UpdateDraftHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, request.ToInput(), request.RowVersion!.Value, cancellationToken);

    /// <summary>Discard a Draft (version author or Admin); not version 1.</summary>
    [HttpDelete("{versionId:guid}", Name = "deleteDraft")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid versionId, [FromServices] DeleteDraftHandler handler, CancellationToken cancellationToken)
    {
        await handler.HandleAsync(versionId, cancellationToken);
        return NoContent();
    }

    /// <summary>YAML of an unsaved editor state; level-1 problems come back in <c>errors</c> with 200.</summary>
    [HttpPost("{versionId:guid}/preview", Name = "previewVersionYaml")]
    [EnableRateLimiting(RateLimitingSetup.PreviewPolicy)]
    [ProducesResponseType<YamlPreviewDto>(StatusCodes.Status200OK)]
    public Task<YamlPreviewDto> Preview(
        Guid versionId,
        [FromBody] VersionContentRequest request,
        [FromServices] PreviewVersionYamlHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, request.ToInput(), cancellationToken);

    /// <summary>
    /// File download (api.md §8): <c>Content-Disposition</c> with the slug of the current playbook name and
    /// <c>X-Content-Sha256</c> of the returned bytes (both exposed through CORS).
    /// </summary>
    [HttpGet("{versionId:guid}/yaml", Name = "downloadVersionYaml")]
    [ProducesResponseType<string>(StatusCodes.Status200OK, "application/yaml")]
    public async Task<IActionResult> Download(Guid versionId, [FromServices] DownloadVersionYamlHandler handler, CancellationToken cancellationToken)
    {
        var file = await handler.HandleAsync(versionId, cancellationToken);

        // The slug is [a-z0-9-] only, so the quoted filename needs no escaping.
        Response.Headers.ContentDisposition = $"attachment; filename=\"{file.FileName}\"";
        Response.Headers[ContentSha256Header] = file.Sha256;
        return File(file.Content, YamlContentType);
    }

    /// <summary>Validation history of a version, newest first (any role).</summary>
    [HttpGet("{versionId:guid}/validations", Name = "listValidations")]
    [Tags("Validation")]
    [ProducesResponseType<IReadOnlyList<ValidationRunDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<ValidationRunDto>> ListValidations(
        Guid versionId,
        [FromServices] ListValidationsHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, cancellationToken);

    /// <summary>
    /// Validate the saved Draft (version author): level 1, then syntax-check and ansible-lint in the tooling service. Tool
    /// findings are data in the 200 body; a tooling failure or timeout is 503 and stores nothing.
    /// </summary>
    [HttpPost("{versionId:guid}/validations", Name = "validateVersion")]
    [Tags("Validation")]
    [Authorize(Policy = AuthPolicies.RequireAuthor)]
    [EnableRateLimiting(RateLimitingSetup.ValidationPolicy)]
    [ProducesResponseType<ValidationResultDto>(StatusCodes.Status200OK)]
    public Task<ValidationResultDto> Validate(Guid versionId, [FromServices] ValidateVersionHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, cancellationToken);

    /// <summary>Submit the Draft for review (version author): Draft → InReview, the YAML is frozen.</summary>
    [HttpPost("{versionId:guid}/submit", Name = "submitVersion")]
    [Authorize(Policy = AuthPolicies.RequireAuthor)]
    [ProducesResponseType<PlaybookVersionDto>(StatusCodes.Status200OK)]
    public Task<PlaybookVersionDto> Submit(Guid versionId, [FromServices] SubmitVersionHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(versionId, cancellationToken);
}
