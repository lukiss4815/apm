using Apm.Api.Errors;
using Apm.Application.Common.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Apm.Api.Auth;

/// <summary>
/// The single place that writes the bodies of 401 and 403 (api.md §6.1). Works with any scheme (JwtBearer or the test
/// handler): the scheme's challenge sets 401 and <c>WWW-Authenticate</c>, then the ProblemDetails body is written.
/// </summary>
public sealed class ProblemDetailsAuthorizationResultHandler(ProblemWriter problemWriter) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            if (policy.AuthenticationSchemes.Count > 0)
            {
                foreach (var scheme in policy.AuthenticationSchemes)
                {
                    await context.ChallengeAsync(scheme);
                }
            }
            else
            {
                await context.ChallengeAsync();
            }

            await problemWriter.WriteAsync(context, StatusCodes.Status401Unauthorized, ErrorCodes.Unauthorized);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            if (policy.AuthenticationSchemes.Count > 0)
            {
                foreach (var scheme in policy.AuthenticationSchemes)
                {
                    await context.ForbidAsync(scheme);
                }
            }
            else
            {
                await context.ForbidAsync();
            }

            await problemWriter.WriteAsync(context, StatusCodes.Status403Forbidden, ErrorCodes.Forbidden);
            return;
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
