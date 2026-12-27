using Apm.Application.Interfaces;
using Apm.Infrastructure.HealthChecks;
using Apm.Infrastructure.Modules;
using Apm.Infrastructure.Persistence;
using Apm.Infrastructure.Persistence.Repositories;
using Apm.Infrastructure.Tooling;
using Apm.Infrastructure.Yaml;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Apm.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Apm";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // Resolved lazily: the process can start (and /health/live answers) without a database.
        services.AddSingleton(sp =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string '{ConnectionStringName}' is not configured (ConnectionStrings__{ConnectionStringName}).");
            }

            return NpgsqlDataSource.Create(connectionString);
        });

        services.AddDbContext<AppDbContext>((sp, options) => ConfigureDbContext(options, sp.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IHostGroupRepository, HostGroupRepository>();
        services.AddScoped<IModuleRepository, ModuleRepository>();
        services.AddScoped<IPlaybookRepository, PlaybookRepository>();
        services.AddScoped<IPlaybookVersionRepository, PlaybookVersionRepository>();
        services.AddScoped<IValidationRunRepository, ValidationRunRepository>();
        services.AddScoped<IReviewRepository, ReviewRepository>();
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<IAuditEventReader, AuditEventReader>();
        services.AddScoped<IModuleCatalogConfigSource, ModuleCatalogConfigSource>();
        services.AddSingleton<IPlaybookYamlGenerator, YamlPlaybookGenerator>();

        AddTooling(services);

        services.AddSingleton<DatabaseHealthCheck>();

        return services;
    }

    private static void AddTooling(IServiceCollection services)
    {
        // Validated by the startup validator (Program.cs) before the database is touched.
        services.AddOptions<ToolingOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                var section = configuration.GetSection(ToolingOptions.SectionName);
                options.BaseUrl = section["BaseUrl"];
                if (section["TimeoutSeconds"] is { } timeout)
                {
                    options.TimeoutSeconds = int.TryParse(timeout, out var seconds) ? seconds : 0;
                }
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ToolingOptions>, ToolingOptionsValidator>();

        services.AddHttpClient<IAnsibleTooling, AnsibleToolingClient>(AnsibleToolingClient.HttpClientName, (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<ToolingOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl!.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
    }

    internal static void ConfigureDbContext(DbContextOptionsBuilder options, NpgsqlDataSource dataSource)
        => options.UseNpgsql(dataSource).UseSnakeCaseNamingConvention();

    internal static void ConfigureDbContext(DbContextOptionsBuilder options, string connectionString)
        => options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
}
