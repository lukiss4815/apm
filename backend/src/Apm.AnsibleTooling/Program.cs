using Apm.AnsibleTooling;
using Apm.AnsibleTooling.Contracts;
using Apm.AnsibleTooling.ModuleDocs;
using Apm.AnsibleTooling.Processes;
using Apm.AnsibleTooling.Validation;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Read the installed Ansible versions once, before the host is built (ansible-integration.md §7.1).
// Any failure throws here and the process exits, so the container never becomes healthy.
var timeout = ToolingConfiguration.GetProcessTimeout(builder.Configuration);
var validationSettings = ToolingConfiguration.GetValidationSettings(builder.Configuration);
var versions = await AnsibleVersionProbe.ReadAsync(timeout);
builder.Services.AddSingleton(versions);
builder.Services.AddSingleton(new ProcessRunner(timeout));
builder.Services.AddSingleton<IAnsibleDocRunner, AnsibleDocRunner>();
builder.Services.AddSingleton(validationSettings);
builder.Services.AddSingleton(new ValidationGate(validationSettings.MaxConcurrentValidations, ValidationGate.DefaultWait));
builder.Services.AddSingleton<IValidationToolRunner, ValidationToolRunner>();

// Every error of the service is ProblemDetails: invalid request 400, body too large 413, tool failure 500,
// overloaded 503, timeout 504 (§7.1).
builder.Services.AddProblemDetails();

// Unparsable bodies are a 400 in every environment (Development would otherwise throw → 500), and a body over the
// endpoint's size limit a 413; the status code pages middleware writes the ProblemDetails body.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapGet("/health", (AnsibleVersions v) => new ToolingHealthResponse("ok", v.AnsibleCore, v.AnsibleLint));
app.MapPost("/v1/module-docs", ModuleDocsEndpoint.HandleAsync);

// The JSON encoding of 1 MiB of YAML is larger than 1 MiB, so the body limit is 4 MB (#17); module-docs keeps
// Kestrel's default limit.
app.MapPost("/v1/validate", ValidateEndpoint.HandleAsync)
    .WithMetadata(new RequestSizeLimitAttribute(ValidateEndpoint.MaxRequestBodyBytes));

app.Run();
