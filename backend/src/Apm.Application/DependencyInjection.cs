using Apm.Application.Features.HostGroups;
using Apm.Application.Features.Modules;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Features.Playbooks.Validation;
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

        services.AddScoped<ListHostGroupsHandler>();
        services.AddScoped<CreateHostGroupHandler>();
        services.AddScoped<UpdateHostGroupHandler>();
        services.AddScoped<ArchiveHostGroupHandler>();
        services.AddScoped<SeedHostGroupsHandler>();

        services.AddScoped<ListModulesHandler>();
        services.AddScoped<GetModuleHandler>();
        services.AddScoped<UpdateModuleSettingsHandler>();
        services.AddScoped<ImportModulesHandler>();
        services.AddScoped<SeedModuleCatalogHandler>();

        // Pure code over the generator port (registered by AddInfrastructure).
        services.AddSingleton<Level1Validator>();
        return services;
    }
}
