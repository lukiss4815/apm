using System.ComponentModel.DataAnnotations;
using Apm.Api.Auth;
using Apm.Api.Validation;
using Apm.Application.Features.Modules;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>Schema <c>ModuleSettingsUpdate</c>.</summary>
public sealed class ModuleSettingsUpdateRequest
{
    // Nullable so that a missing value is reported (a plain bool would silently default to false).
    [Required(ErrorMessage = "isEnabled is required.")]
    public bool? IsEnabled { get; set; }
}

[ApiController]
[Authorize]
[Route("api/v1/modules")]
[Tags("Modules")]
public sealed class ModulesController : ControllerBase
{
    /// <summary>Sorted by FQCN. <c>includeDisabled</c> is honoured for Admin and ignored for other roles.</summary>
    [HttpGet(Name = "listModules")]
    [ProducesResponseType<IReadOnlyList<ModuleSummaryDto>>(StatusCodes.Status200OK)]
    public Task<IReadOnlyList<ModuleSummaryDto>> List(
        [FromServices] ListModulesHandler handler,
        CancellationToken cancellationToken,
        [FromQuery, MaxLength(100, ErrorMessage = "search must be at most 100 characters.")]
        [NoControlCharacters(ErrorMessage = "search must not contain control characters.")]
        string? search = null,
        [FromQuery] bool includeDisabled = false)
        => handler.HandleAsync(search, includeDisabled, cancellationToken);

    /// <summary>Full definition for the task form; a disabled module is returned too (404 only for an unknown FQCN).</summary>
    [HttpGet("{fqcn:fqcn}", Name = "getModule")]
    [ProducesResponseType<ModuleDefinitionDto>(StatusCodes.Status200OK)]
    public Task<ModuleDefinitionDto> Get(string fqcn, [FromServices] GetModuleHandler handler, CancellationToken cancellationToken)
        => handler.HandleAsync(fqcn, cancellationToken);

    [HttpPatch("{fqcn:fqcn}", Name = "updateModuleSettings")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    [ProducesResponseType<ModuleSummaryDto>(StatusCodes.Status200OK)]
    public Task<ModuleSummaryDto> UpdateSettings(
        string fqcn,
        [FromBody] ModuleSettingsUpdateRequest request,
        [FromServices] UpdateModuleSettingsHandler handler,
        CancellationToken cancellationToken)
        => handler.HandleAsync(fqcn, request.IsEnabled!.Value, cancellationToken);

    /// <summary>Synchronous, all-or-nothing import from ansible-doc; the configuration comes from modules.json (no body).</summary>
    [HttpPost("import", Name = "importModules")]
    [Authorize(Policy = AuthPolicies.RequireAdmin)]
    [ProducesResponseType<ModuleImportResultDto>(StatusCodes.Status200OK)]
    public Task<ModuleImportResultDto> Import(
        [FromServices] ImportModulesHandler handler,
        [FromServices] ICurrentUser currentUser,
        CancellationToken cancellationToken)
        => handler.HandleAsync(currentUser, cancellationToken);
}
