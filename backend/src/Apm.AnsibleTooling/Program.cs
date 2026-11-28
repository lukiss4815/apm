using Apm.AnsibleTooling;
using Apm.AnsibleTooling.Contracts;

var builder = WebApplication.CreateBuilder(args);

// Read the installed Ansible versions once, before the host is built (ansible-integration.md §7.1).
// Any failure throws here and the process exits, so the container never becomes healthy.
var timeout = ToolingConfiguration.GetProcessTimeout(builder.Configuration);
var versions = await AnsibleVersionProbe.ReadAsync(timeout);
builder.Services.AddSingleton(versions);

var app = builder.Build();

app.MapGet("/health", (AnsibleVersions v) => new ToolingHealthResponse("ok", v.AnsibleCore, v.AnsibleLint));

app.Run();
