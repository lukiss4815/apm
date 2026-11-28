using System.Security.Claims;
using Apm.Api.Auth;
using Apm.Application.Features.Users.ProvisionCurrentUser;
using Microsoft.AspNetCore.Authorization;

namespace Apm.Api.Users;

/// <summary>
/// Runs after authentication and authorization on authenticated API requests, before controllers (authentication.md §4.1).
/// Extracts the validated claims and calls the provisioning use case; contains no persistence logic. Never logs tokens.
/// </summary>
public sealed partial class UserProvisioningMiddleware(RequestDelegate next, ILogger<UserProvisioningMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ProvisionCurrentUserHandler handler, CurrentUserContext currentUser)
    {
        if (!RequiresUser(context))
        {
            await next(context);
            return;
        }

        var identity = ExtractIdentity(context.User);
        var user = await handler.HandleAsync(identity, context.RequestAborted);
        currentUser.Set(user);

        using (logger.BeginScope(new Dictionary<string, object> { ["UserId"] = user.Id }))
        {
            LogResolved(logger, user.Id);
            await next(context);
        }
    }

    /// <summary>
    /// Every authenticated request to an endpoint that is not <c>[AllowAnonymous]</c> – independent of how its
    /// authorization is declared (<c>[Authorize]</c>, <c>RequireAuthorization(policy)</c>, requirement attributes, …).
    /// No endpoint (unmatched route → 404) or anonymous endpoints (health) → no provisioning.
    /// </summary>
    internal static bool RequiresUser(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var endpoint = context.GetEndpoint();
        return endpoint is not null && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null;
    }

    private static ExternalIdentity ExtractIdentity(ClaimsPrincipal principal)
    {
        // Both claims are required by JwtBearerEvents.OnTokenValidated (iss validated against Auth:Issuer). There is no
        // fallback: a principal without them is a configuration bug and must not create an identity.
        var subject = RequiredClaim(principal, ApmClaimTypes.Subject);
        var issuer = RequiredClaim(principal, ApmClaimTypes.Issuer);

        var displayName = FirstNonBlank(
            principal.FindFirst(ApmClaimTypes.Name)?.Value,
            principal.FindFirst(ApmClaimTypes.PreferredUsername)?.Value,
            subject);
        var email = principal.FindFirst(ApmClaimTypes.Email)?.Value;
        var roles = principal.FindAll(ApmClaimTypes.Role).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList();

        return new ExternalIdentity(issuer, subject, displayName, string.IsNullOrWhiteSpace(email) ? null : email, roles);
    }

    private static string RequiredClaim(ClaimsPrincipal principal, string type)
    {
        var value = principal.FindFirst(type)?.Value;
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"The authenticated principal has no '{type}' claim.")
            : value;
    }

    private static string FirstNonBlank(params string?[] values) => values.First(v => !string.IsNullOrWhiteSpace(v))!;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Resolved current user {UserId}.")]
    private static partial void LogResolved(ILogger logger, Guid userId);
}
