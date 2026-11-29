using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Features.HostGroups;
using Apm.Application.Features.Modules.ImportModules;
using Microsoft.Extensions.Options;

namespace Apm.Api.Seeding;

/// <summary>
/// Development seeding (AD-12, database.md §9): runs only when the environment is Development <b>and</b>
/// <c>Database:SeedDataOnStartup=true</c>; the flag is ignored in every other environment.
/// </summary>
public static partial class DevelopmentSeeding
{
    public const string FlagKey = "Database:SeedDataOnStartup";

    public static bool IsEnabled(IHostEnvironment environment, IConfiguration configuration)
        => environment.IsDevelopment() && configuration.GetValue<bool>(FlagKey);

    /// <summary>Part 1 – host groups, synchronously after the migrations and before the API accepts requests.</summary>
    public static async Task SeedHostGroupsAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var inserted = await scope.ServiceProvider.GetRequiredService<SeedHostGroupsHandler>().HandleAsync(cancellationToken);
        LogHostGroupsSeeded(logger, inserted.Count, string.Join(", ", inserted));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seeding: inserted {Count} host group(s) [{Names}].")]
    private static partial void LogHostGroupsSeeded(ILogger logger, int count, string names);
}

/// <summary>Retry policy of the background module import (database.md §9: at most 6 attempts, 10 s apart).</summary>
public sealed class ModuleCatalogSeedingOptions
{
    public int MaxAttempts { get; set; } = 6;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Part 2 – the initial module import in the background (does not delay readiness), through the same import use case as
/// <c>POST /api/v1/modules/import</c>, only while the catalog is empty. Attempts that fail because the tooling service is
/// still starting (<c>ansible_service_unavailable</c> / <c>ansible_service_timeout</c>) are retried; any other failure, or
/// the last failed attempt, is logged as a warning and is not fatal – the Admin then imports manually.
/// </summary>
public sealed partial class ModuleCatalogSeedingService(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    IConfiguration configuration,
    IOptions<ModuleCatalogSeedingOptions> options,
    TimeProvider timeProvider,
    ILogger<ModuleCatalogSeedingService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!DevelopmentSeeding.IsEnabled(environment, configuration))
        {
            return;
        }

        // Leave StartAsync immediately: the import must not delay the start of the API.
        await Task.Yield();

        var settings = options.Value;
        for (var attempt = 1; attempt <= settings.MaxAttempts; attempt++)
        {
            try
            {
                // Each attempt re-checks that the catalog is still empty (an Admin may have imported meanwhile).
                await using var scope = scopeFactory.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<SeedModuleCatalogHandler>().ImportIfEmptyAsync(stoppingToken);
                if (result is null)
                {
                    LogSkipped(logger);
                }
                else
                {
                    LogImported(logger, result.Imported, result.AnsibleCore, attempt);
                }

                return;
            }
            catch (AppException ex) when (IsToolingStarting(ex) && attempt < settings.MaxAttempts)
            {
                LogRetry(logger, attempt, settings.MaxAttempts, ex.Code, settings.RetryDelay.TotalSeconds);
                try
                {
                    await Task.Delay(settings.RetryDelay, timeProvider, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogFailed(logger, attempt, ex is AppException app ? app.Code : ex.GetType().Name, ex);
                return;
            }
        }
    }

    private static bool IsToolingStarting(AppException ex)
        => ex.Code is ErrorCodes.AnsibleServiceUnavailable or ErrorCodes.AnsibleServiceTimeout;

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seeding: the module catalog is not empty; no import.")]
    private static partial void LogSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seeding: imported {Imported} modules (ansible-core {AnsibleCore}) on attempt {Attempt}.")]
    private static partial void LogImported(ILogger logger, int imported, string ansibleCore, int attempt);

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seeding: module import attempt {Attempt}/{MaxAttempts} failed ({Code}); retrying in {DelaySeconds} s.")]
    private static partial void LogRetry(ILogger logger, int attempt, int maxAttempts, string code, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development seeding: module import failed on attempt {Attempt} ({Reason}); not retried. An Admin can import the modules manually.")]
    private static partial void LogFailed(ILogger logger, int attempt, string reason, Exception exception);
}
