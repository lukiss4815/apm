using Apm.AnsibleTooling;
using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.ModuleDocs;
using Apm.AnsibleTooling.Processes;

var builder = WebApplication.CreateBuilder(args);

// Read the installed Ansible versions once, before the host is built (ansible-integration.md §7.1).
// Any failure throws here and the process exits, so the container never becomes healthy.
var timeout = ToolingConfiguration.GetProcessTimeout(builder.Configuration);
var versions = await AnsibleVersionProbe.ReadAsync(timeout);
builder.Services.AddSingleton(versions);
builder.Services.AddSingleton(new ProcessRunner(timeout));
builder.Services.AddSingleton<IAnsibleDocRunner, AnsibleDocRunner>();

// Every error of the service is ProblemDetails: invalid request 400, tool failure 500, timeout 504 (§7.1).
builder.Services.AddProblemDetails();

// Unparsable bodies are a 400 in every environment (Development would otherwise throw → 500); the status code pages
// middleware writes the ProblemDetails body.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/health", (AnsibleVersions v) => new ToolingHealthResponse("ok", v.AnsibleCore, v.AnsibleLint));
app.MapPost("/v1/module-docs", ModuleDocsEndpoint.HandleAsync);

app.Run();
