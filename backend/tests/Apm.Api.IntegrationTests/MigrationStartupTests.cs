using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;

namespace Apm.Api.IntegrationTests;

/// <summary>AD-12: migrations run on startup only in Development AND with Database:ApplyMigrationsOnStartup=true.</summary>
public sealed class MigrationStartupTests(PostgresContainerFixture postgres)
{
    [Theory]
    [InlineData("Development", true, true)]
    [InlineData("Development", false, false)]
    [InlineData("Production", true, false)]
    public async Task Migrations_are_applied_only_in_development_with_the_flag(string environment, bool flag, bool expectMigrated)
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        // Outside Development the Auth options must be valid to start (https metadata, AuthOptionsValidator).
        await using var factory = new ApiFactory(
            connectionString,
            environment: environment,
            applyMigrations: flag,
            settings: new Dictionary<string, string> { ["Auth:MetadataAddress"] = "https://keycloak.example.test/realms/apm/.well-known/openid-configuration" });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var migrated = await Db.ScalarAsync<bool>(connectionString, "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL");
        Assert.Equal(expectMigrated, migrated);
        if (expectMigrated)
        {
            Assert.Equal(1L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM users WHERE id = '00000000-0000-0000-0000-000000000001'"));
        }
    }

    [Fact]
    public async Task Invalid_options_stop_startup_before_migrations_touch_the_database()
    {
        // Development + migration flag (would migrate), but the Auth section is invalid.
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(
            connectionString,
            environment: "Development",
            applyMigrations: true,
            settings: new Dictionary<string, string> { ["Auth:Audience"] = "" });

        var error = StartupFailure.AssertOptionsInvalid<Apm.Api.Auth.AuthOptions>(factory);

        Assert.Contains(error.Failures, f => f.StartsWith("Auth:Audience is required", StringComparison.Ordinal));
        Assert.Equal(0L, await Db.ScalarAsync<long>(
            connectionString,
            "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public'"));
    }
}
