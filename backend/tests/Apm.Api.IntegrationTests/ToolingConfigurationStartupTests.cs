using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Infrastructure.Tooling;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// A wrong Tooling configuration (API → tooling client) stops the host at startup with a clear message, like the Auth
/// options: ValidateOnStart with ToolingOptionsValidator, run by Program.cs before the migrations.
/// </summary>
public sealed class ToolingConfigurationStartupTests(PostgresContainerFixture postgres)
{
    private const string UnusedDatabase = "Host=unused.invalid;Database=apm";

    private static ApiFactory Factory(Dictionary<string, string> settings, string connectionString = UnusedDatabase, bool applyMigrations = false)
        => new(connectionString, applyMigrations: applyMigrations, settings: settings);

    [Theory]
    [InlineData("", "Tooling:BaseUrl is required (env Tooling__BaseUrl).")]
    [InlineData("ansible-tooling:8080", "Tooling:BaseUrl 'ansible-tooling:8080' is not an absolute http(s) URL (env Tooling__BaseUrl).")]
    [InlineData("ftp://ansible-tooling", "Tooling:BaseUrl 'ftp://ansible-tooling' is not an absolute http(s) URL (env Tooling__BaseUrl).")]
    [InlineData("not a url", "Tooling:BaseUrl 'not a url' is not an absolute http(s) URL (env Tooling__BaseUrl).")]
    public async Task An_invalid_base_url_fails_at_startup(string baseUrl, string expected)
    {
        await using var factory = Factory(new() { ["Tooling:BaseUrl"] = baseUrl });

        var error = StartupFailure.AssertOptionsInvalid<ToolingOptions>(factory);

        Assert.Equal(expected, Assert.Single(error.Failures));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("7.5")]
    [InlineData("601")]
    [InlineData("3000000")]
    public async Task A_timeout_outside_1_to_600_or_unparsable_fails_at_startup(string timeout)
    {
        await using var factory = Factory(new() { ["Tooling:TimeoutSeconds"] = timeout });

        var error = StartupFailure.AssertOptionsInvalid<ToolingOptions>(factory);

        Assert.Equal(
            $"Tooling:TimeoutSeconds must be a whole number of seconds from 1 to 600 (env Tooling__TimeoutSeconds), but is '{timeout}'.",
            Assert.Single(error.Failures));
    }

    [Fact]
    public async Task An_invalid_base_url_is_shown_without_credentials_or_query()
    {
        await using var factory = Factory(new() { ["Tooling:BaseUrl"] = "ftp://svc:s3cr3t@tooling:8080/x?token=abc123" });

        var error = StartupFailure.AssertOptionsInvalid<ToolingOptions>(factory);

        var message = Assert.Single(error.Failures);
        Assert.Equal("Tooling:BaseUrl 'ftp://***@tooling:8080/x?***' is not an absolute http(s) URL (env Tooling__BaseUrl).", message);
        Assert.DoesNotContain("s3cr3t", message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", message, StringComparison.Ordinal);
        // The Critical startup entry (Program.cs) carries the same text, in its message and in its exception.
        Assert.Contains(factory.Logs.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Critical);
        Assert.DoesNotContain(factory.Logs.Entries, e => (e.Message + e.Exception).Contains("s3cr3t", StringComparison.Ordinal) || (e.Message + e.Exception).Contains("abc123", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_largest_allowed_timeout_starts()
    {
        await using var factory = Factory(new() { ["Tooling:TimeoutSeconds"] = "600" });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Both_problems_are_reported_together()
    {
        await using var factory = Factory(new() { ["Tooling:BaseUrl"] = "", ["Tooling:TimeoutSeconds"] = "0" });

        var error = StartupFailure.AssertOptionsInvalid<ToolingOptions>(factory);

        Assert.Equal(2, error.Failures.Count());
    }

    [Fact]
    public async Task Valid_tooling_settings_start()
    {
        await using var factory = Factory(new() { ["Tooling:BaseUrl"] = "https://tooling.example.test/", ["Tooling:TimeoutSeconds"] = "20" });

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_tooling_settings_stop_startup_before_migrations_touch_the_database()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = Factory(new() { ["Tooling:BaseUrl"] = "" }, connectionString, applyMigrations: true);

        StartupFailure.AssertOptionsInvalid<ToolingOptions>(factory);

        Assert.Equal(0L, await Db.ScalarAsync<long>(
            connectionString,
            "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public'"));
    }
}
