using Apm.Application.Features.Audit;
using Apm.Application.Features.HostGroups;
using Apm.Application.Features.Modules;
using Apm.Application.Features.Modules.ImportModules;
using Apm.Application.Features.Playbooks;
using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Features.Reviews;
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

        services.AddScoped<PlaybookReader>();
        services.AddScoped<ListPlaybooksHandler>();
        services.AddScoped<CreatePlaybookHandler>();
        services.AddScoped<GetPlaybookHandler>();
        services.AddScoped<UpdatePlaybookHandler>();
        services.AddScoped<ArchivePlaybookHandler>();
        services.AddScoped<ListVersionsHandler>();
        services.AddScoped<CreateDraftHandler>();
        services.AddScoped<GetVersionHandler>();
        services.AddScoped<UpdateDraftHandler>();
        services.AddScoped<DeleteDraftHandler>();
        services.AddScoped<PreviewVersionYamlHandler>();
        services.AddScoped<DownloadVersionYamlHandler>();
        services.AddScoped<ListValidationsHandler>();
        services.AddScoped<ValidateVersionHandler>();
        services.AddScoped<SubmitVersionHandler>();

        services.AddScoped<CreateReviewHandler>();
        services.AddScoped<ListPendingReviewsHandler>();
        services.AddScoped<ListAuditEventsHandler>();

        // Pure code over the generator port (registered by AddInfrastructure).
        services.AddSingleton<Level1Validator>();
        return services;
    }
}
