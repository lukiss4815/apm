using Apm.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Apm.Api.Auth;

public static class AuthenticationSetup
{
    public static IServiceCollection AddApmAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        // A wrong Auth configuration stops the host at startup with a clear message (AuthOptionsValidator).
        services.AddOptions<AuthOptions>().Bind(configuration.GetSection(AuthOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configured from IOptions (not read eagerly) so environment and test overrides always apply.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((options, auth) =>
            {
                var settings = auth.Value;
                options.MetadataAddress = settings.MetadataAddress;
                options.RequireHttpsMetadata = settings.RequireHttpsMetadata;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.ValidIssuer = settings.Issuer;
                options.TokenValidationParameters.ValidAudience = settings.Audience;
                options.TokenValidationParameters.NameClaimType = ApmClaimTypes.PreferredUsername;
                options.TokenValidationParameters.RoleClaimType = ApmClaimTypes.Role;
                options.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
                options.Events = new JwtBearerEvents
                {
                    // Required claims: issuer and subject identify the user (user_identities); no fallback for either.
                    // OnChallenge is intentionally not handled: the authorization result handler writes the body.
                    OnTokenValidated = context =>
                    {
                        if (string.IsNullOrWhiteSpace(context.Principal?.FindFirst(ApmClaimTypes.Issuer)?.Value))
                        {
                            context.Fail("The token has no issuer.");
                        }
                        else if (string.IsNullOrWhiteSpace(context.Principal?.FindFirst(ApmClaimTypes.Subject)?.Value))
                        {
                            context.Fail("The token has no subject.");
                        }

                        return Task.CompletedTask;
                    },
                };
            });

        services.AddTransient<IClaimsTransformation, KeycloakRolesClaimsTransformation>();

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.RequireAuthor, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Author))
            .AddPolicy(AuthPolicies.RequireReviewer, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Reviewer))
            .AddPolicy(AuthPolicies.RequireAdmin, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Admin));

        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationResultHandler>();

        return services;
    }
}
