using Apm.Api.IntegrationTests.TestApi;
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
/// Test-only controllers (<see cref="TestEndpointsController"/>) are added as an application part.
/// </summary>
public sealed class ApiFactory(
    string connectionString,
    AuthMode authMode = AuthMode.TestHandler,
    FakeIdentityProvider? identityProvider = null,
    string environment = "Development",
    bool applyMigrations = true,
    IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
{
    public string ConnectionString { get; } = connectionString;

    /// <summary>Log entries written by the host (in addition to the regular providers).</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Apm", ConnectionString);
        builder.UseSetting("Database:ApplyMigrationsOnStartup", applyMigrations ? "true" : "false");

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
        });
    }

    /// <summary>Client authenticated through <see cref="TestAuthHandler"/> as one of its predefined users.</summary>
    public HttpClient CreateClientAs(string user)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, user);
        return client;
    }
}
