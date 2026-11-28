using Apm.Application.Features.Users.GetMe;
using Apm.Application.Features.Users.ProvisionCurrentUser;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ProvisionCurrentUserHandler>();
        services.AddScoped<GetMeHandler>();
        return services;
    }
}
