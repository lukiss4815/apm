using Apm.Application.Features.Users.GetMe;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Apm.Api.Controllers;

/// <summary>Schema <c>Me</c> of the contract.</summary>
public sealed record MeResponse(Guid Id, string? Email, string DisplayName, IReadOnlyList<string> Roles);

[ApiController]
[Authorize]
[Route("api/v1/me")]
[Tags("Me")]
public sealed class MeController(GetMeHandler getMe) : ControllerBase
{
    /// <summary>Current user and roles (the profile is provisioned before this action runs).</summary>
    [HttpGet(Name = "getMe")]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK)]
    public async Task<MeResponse> GetMe(CancellationToken cancellationToken)
    {
        var me = await getMe.HandleAsync(cancellationToken);
        return new MeResponse(me.Id, me.Email, me.DisplayName, me.Roles);
    }
}
