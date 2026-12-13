using System.Reflection;
using Apm.Api.Auth;
using Apm.Api.Errors;
using Apm.Api.RateLimiting;
using Apm.Api.Routing;
using Apm.Api.Seeding;
using Apm.Api.Users;
using Apm.Application;
using Apm.Application.Interfaces;
using Apm.Infrastructure;
using Apm.Infrastructure.HealthChecks;
using Apm.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Request body limit stays in Kestrel; the exception handler maps it to 413 payload_too_large (api.md §9).
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = ApiLimits.MaxRequestBodyBytes);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddApplication();
builder.Services.AddInfrastructure();

builder.Services.AddApmProblemDetails();
builder.Services.AddApmAuthentication(builder.Configuration);
builder.Services.AddApmRateLimiting();
builder.Services.AddScoped<CurrentUserContext>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUserContext>());
// {fqcn:fqcn}: a malformed FQCN does not match the route (404, api.md §3).
builder.Services.Configure<RouteOptions>(options => options.SetParameterPolicy<FqcnRouteConstraint>(FqcnRouteConstraint.Name));
builder.Services.AddControllers()
    // A JSON string where the contract has a number is a wrong JSON type (api.md §3 step 2: 400); the web defaults would
    // accept "1" for an integer.
    .AddJsonOptions(options => options.JsonSerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict)
    .AddApmModelValidation();

// Development seeding, part 2 (background module import). The service checks AD-12 itself and otherwise does nothing.
builder.Services.AddOptions<ModuleCatalogSeedingOptions>();
builder.Services.AddHostedService<ModuleCatalogSeedingService>();

var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(corsOrigins)
    .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
    .WithHeaders("Authorization", "Content-Type")
    .WithExposedHeaders("Content-Disposition", "X-Content-Sha256", "Location", "Retry-After")
    // Browsers cache the preflight result, so the web app does not send an OPTIONS request before every API call.
    .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

// Liveness has no checks (process only); readiness checks the database only.
// The Ansible tooling service is deliberately not a readiness dependency (AD-15).
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [HealthTags.Ready]);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
// api.md §3 step 1c: after authorization (partitioned by the token's sub, 401/403 never count), before model binding.
app.UseRateLimiter();
app.UseMiddleware<UserProvisioningMiddleware>();

// Health endpoints are anonymous and short-circuit right after routing: probes carry no token, and liveness must not
// depend on authentication configuration (e.g. metadata settings that are only valid in some environments).
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous().ShortCircuit();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(HealthTags.Ready) })
    .AllowAnonymous()
    .ShortCircuit();
app.MapControllers().RequireAuthorization();

// Startup failures (invalid options from ValidateOnStart, failed migrations, port in use, …) are logged at Critical and
// end the process with exit code 1 instead of an unhandled-exception crash.
// StartAsync + WaitForShutdownAsync instead of RunAsync: RunAsync disposes the host (and its loggers) before the
// exception reaches the catch block, so the Critical entry could not be written.
// When the API is hosted in-process (WebApplicationFactory in the integration tests), this assembly is not the entry
// assembly and the exception is rethrown, so the host owner sees the failure.
var ownsProcess = Assembly.GetEntryAssembly() == typeof(Program).Assembly;
var exitCode = 0;
try
{
    // Run every ValidateOnStart validation (e.g. Auth options) BEFORE the database is touched, so a misconfigured
    // instance never applies migrations. StartAsync would validate too, but only after the migrations.
    app.Services.GetRequiredService<IStartupValidator>().Validate();

    // AD-12: auto-migrate only in Development and only when explicitly enabled (docker compose sets the flag).
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup"))
    {
        app.Logger.LogInformation("Applying database migrations (Development, Database:ApplyMigrationsOnStartup=true).");
        await DatabaseMigrator.ApplyMigrationsAsync(app.Services, CancellationToken.None);
        app.Logger.LogInformation("Database migrations applied.");
    }

    // AD-12 / database.md §9: development seeding only in Development and only when explicitly enabled (compose sets it).
    // Host groups are seeded here, synchronously, before the API accepts requests; the module import runs in the background.
    if (DevelopmentSeeding.IsEnabled(app.Environment, app.Configuration))
    {
        await DevelopmentSeeding.SeedHostGroupsAsync(app.Services, app.Logger, CancellationToken.None);
    }

    await app.StartAsync();
    await app.WaitForShutdownAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    app.Logger.LogCritical(ex, "APM API failed to start: {Reason}", ex.Message);
    if (!ownsProcess)
    {
        throw;
    }

    exitCode = 1;
}
finally
{
    // Disposing flushes the console logger, so the Critical entry is written before the process exits.
    await app.DisposeAsync();
}

return exitCode;

internal static class HealthTags
{
    public const string Ready = "ready";
}

internal static class ApiLimits
{
    public const long MaxRequestBodyBytes = 1024 * 1024;
}
