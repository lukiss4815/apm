using System.Net;
using Apm.Api.Auth;
using Apm.Api.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// A wrong Auth configuration stops the host at startup with a clear message (ValidateOnStart, AuthOptionsValidator)
/// instead of turning requests into 500s. No database is needed: the host fails (or starts) before any query.
/// </summary>
public sealed class AuthConfigurationStartupTests
{
    private const string UnusedDatabase = "Host=unused.invalid;Database=apm";
    private const string HttpsMetadata = "https://keycloak.example.test/realms/apm/.well-known/openid-configuration";
    private const string DefaultHttpMetadata = "http://keycloak:8080/realms/apm/.well-known/openid-configuration";

    private static ApiFactory Factory(string environment, Dictionary<string, string> settings)
        => new(UnusedDatabase, environment: environment, applyMigrations: false, settings: settings);

    private static OptionsValidationException AssertStartupFails(ApiFactory factory)
        => StartupFailure.AssertOptionsInvalid<AuthOptions>(factory);

    private static async Task AssertStartsAsync(ApiFactory factory)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Production_with_http_metadata_and_require_https_fails_at_startup()
    {
        // appsettings.json defaults: http://keycloak:8080 metadata with RequireHttpsMetadata=true.
        await using var factory = Factory("Production", []);

        var error = AssertStartupFails(factory);

        var message = Assert.Single(error.Failures);
        Assert.Contains($"Auth:MetadataAddress '{DefaultHttpMetadata}' uses http://", message, StringComparison.Ordinal);
        Assert.Contains("RequireHttpsMetadata is true in environment 'Production'", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_with_http_metadata_and_require_https_true_fails_at_startup()
    {
        // JwtBearer refuses this combination in Development too, so it is a startup error there as well.
        await using var factory = Factory("Development", new() { ["Auth:RequireHttpsMetadata"] = "true" });

        var error = AssertStartupFails(factory);

        var message = Assert.Single(error.Failures);
        Assert.Equal(
            $"Auth:MetadataAddress '{DefaultHttpMetadata}' uses http:// but Auth:RequireHttpsMetadata is true in environment 'Development'. "
            + "Use an https:// metadata URL, or set Auth:RequireHttpsMetadata=false (allowed in Development only; appsettings.Development.json does this).",
            message);
    }

    [Fact]
    public async Task Production_with_https_metadata_starts()
    {
        await using var factory = Factory("Production", new() { ["Auth:MetadataAddress"] = HttpsMetadata });

        await AssertStartsAsync(factory);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Require_https_metadata_false_outside_development_fails_at_startup(string environment)
    {
        // Even with an https:// metadata URL: "false only in Development" (authentication.md §3).
        await using var factory = Factory(environment, new()
        {
            ["Auth:MetadataAddress"] = HttpsMetadata,
            ["Auth:RequireHttpsMetadata"] = "false",
        });

        var error = AssertStartupFails(factory);

        var message = Assert.Single(error.Failures);
        Assert.Equal(
            $"Auth:RequireHttpsMetadata=false is allowed only in Development (environment is '{environment}', authentication.md §3). "
            + "Use an https:// metadata URL.",
            message);
    }

    [Fact]
    public async Task Development_defaults_start_because_appsettings_Development_sets_require_https_false()
    {
        // Base appsettings.json (http metadata, RequireHttpsMetadata=true) + appsettings.Development.json (false).
        await using var factory = Factory("Development", []);

        await AssertStartsAsync(factory);
        Assert.False(factory.Services.GetRequiredService<IOptions<AuthOptions>>().Value.RequireHttpsMetadata);
    }

    [Fact]
    public async Task Development_with_https_metadata_and_require_https_true_starts()
    {
        await using var factory = Factory("Development", new()
        {
            ["Auth:MetadataAddress"] = HttpsMetadata,
            ["Auth:RequireHttpsMetadata"] = "true",
        });

        await AssertStartsAsync(factory);
    }

    [Theory]
    [InlineData("Development", "Auth:Issuer", "", "Auth:Issuer is required")]
    [InlineData("Development", "Auth:Audience", "", "Auth:Audience is required")]
    [InlineData("Development", "Auth:MetadataAddress", "", "Auth:MetadataAddress is required")]
    [InlineData("Production", "Auth:Issuer", "", "Auth:Issuer is required")]
    [InlineData("Production", "Auth:Issuer", "not a url", "Auth:Issuer 'not a url' is not an absolute http(s) URL")]
    public async Task Missing_or_invalid_values_fail_at_startup(string environment, string key, string value, string expected)
    {
        await using var factory = Factory(environment, new() { ["Auth:MetadataAddress"] = HttpsMetadata, [key] = value });

        var error = AssertStartupFails(factory);

        Assert.Contains(error.Failures, f => f.StartsWith(expected, StringComparison.Ordinal));
    }
}
