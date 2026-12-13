using Apm.Api.IntegrationTests.TestApi;
using Apm.Infrastructure.Tooling;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Apm.Api.IntegrationTests.Infrastructure;

public enum AuthMode
{
    /// <summary><see cref="TestAuthHandler"/> replaces JwtBearer as the default scheme.</summary>
    TestHandler,

    /// <summary>The real JwtBearer configuration with test metadata from <see cref="FakeIdentityProvider"/>.</summary>
    Jwt,
}

/// <summary>
/// The real API host on a fresh Testcontainers database. The host runs in Development with
/// <c>Database:ApplyMigrationsOnStartup=true</c> unless stated otherwise, so it migrates its database itself (AD-12).
/// Development seeding stays off (<c>Database:SeedDataOnStartup=false</c>) unless a test sets it, so tests start with no
/// host groups and an empty module catalog (database.md §9). The tooling service is always the
/// <see cref="StubToolingHandler"/> behind the real tooling client; modules.json is the committed backend/config copy
/// unless <c>Modules:ConfigPath</c> is overridden. Test-only controllers are added as an application part. The rate limits
/// are raised far above api.md §9 unless <c>settings</c> sets them (RateLimitTests).
/// </summary>
public sealed class ApiFactory(
    string connectionString,
    AuthMode authMode = AuthMode.TestHandler,
    FakeIdentityProvider? identityProvider = null,
    string environment = "Development",
    bool applyMigrations = true,
    IReadOnlyDictionary<string, string>? settings = null,
    StubToolingHandler? tooling = null,
    Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
{
    public string ConnectionString { get; } = connectionString;

    /// <summary>The stub behind the tooling client of this host.</summary>
    public StubToolingHandler Tooling { get; } = tooling ?? new StubToolingHandler();

    /// <summary>Log entries written by the host (in addition to the regular providers).</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    /// <summary>backend/config/modules.json (the runtime copy of agent-docs/reference/modules.json).</summary>
    public static string CommittedModulesConfig { get; } = FindCommittedModulesConfig();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Apm", ConnectionString);
        builder.UseSetting("Database:ApplyMigrationsOnStartup", applyMigrations ? "true" : "false");
        builder.UseSetting("Database:SeedDataOnStartup", "false");
        builder.UseSetting("Modules:ConfigPath", CommittedModulesConfig);

        // Hosts are shared by many tests of one user; the real limits (api.md §9) are tested by RateLimitTests, which
        // sets them through `settings`.
        builder.UseSetting("RateLimiting:Validation:PermitLimit", "100000");
        builder.UseSetting("RateLimiting:Preview:PermitLimit", "100000");

        if (authMode == AuthMode.Jwt)
        {
            builder.UseSetting("Auth:Issuer", FakeIdentityProvider.Issuer);
            builder.UseSetting("Auth:MetadataAddress", FakeIdentityProvider.MetadataAddress);
            builder.UseSetting("Auth:Audience", FakeIdentityProvider.Audience);
            builder.UseSetting("Auth:RequireHttpsMetadata", "false");
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddMvcCore().AddApplicationPart(typeof(TestEndpointsController).Assembly);

            // Never call a real tooling service from the tests.
            services.AddHttpClient(AnsibleToolingClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Tooling);

            if (authMode == AuthMode.TestHandler)
            {
                services.AddAuthentication(options =>
                    {
                        options.DefaultScheme = TestAuthHandler.SchemeName;
                        options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                        options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                        options.DefaultForbidScheme = TestAuthHandler.SchemeName;
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            }
            else
            {
                var idp = identityProvider ?? throw new InvalidOperationException("Jwt mode needs a FakeIdentityProvider.");

                // Configure (not PostConfigure) so JwtBearer builds its configuration manager with this backchannel.
                services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o => o.BackchannelHttpHandler = idp.Handler);
            }

            configureServices?.Invoke(services);
        });
    }

    /// <summary>Client authenticated through <see cref="TestAuthHandler"/> as one of its predefined users.</summary>
    public HttpClient CreateClientAs(string user)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, user);
        return client;
    }

    private static string FindCommittedModulesConfig()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "backend", "config", "modules.json");
            if (File.Exists(path))
            {
                return path;
            }
        }

        throw new InvalidOperationException("backend/config/modules.json not found above " + AppContext.BaseDirectory);
    }
}
