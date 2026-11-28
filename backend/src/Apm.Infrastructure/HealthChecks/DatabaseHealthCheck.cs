using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Apm.Infrastructure.HealthChecks;

/// <summary>
/// Readiness check: the APM database accepts connections and queries.
/// The response never contains connection details; the exception is only logged by the health check service.
/// </summary>
/// <remarks>
/// The shared <see cref="NpgsqlDataSource"/> singleton is resolved inside the check (not injected), so a missing or
/// malformed connection string – which makes its factory throw – is reported as Unhealthy (503) instead of an
/// unhandled exception (500).
/// </remarks>
public sealed class DatabaseHealthCheck(IServiceProvider serviceProvider) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var dataSource = serviceProvider.GetRequiredService<NpgsqlDataSource>();
            await using var command = dataSource.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Database is unavailable.", ex);
        }
    }
}
