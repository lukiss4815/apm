using Apm.Infrastructure;
using Apm.Infrastructure.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure();

// Liveness has no checks (process only); readiness checks the database only.
// The Ansible tooling service is deliberately not a readiness dependency (AD-15).
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: [HealthTags.Ready]);

var app = builder.Build();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(HealthTags.Ready) });

app.Run();

internal static class HealthTags
{
    public const string Ready = "ready";
}
