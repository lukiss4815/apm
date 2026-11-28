using Apm.Infrastructure.HealthChecks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

        services.AddSingleton<DatabaseHealthCheck>();

        return services;
    }
}
