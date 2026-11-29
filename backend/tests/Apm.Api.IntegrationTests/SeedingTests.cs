using System.Diagnostics;
using System.Net;
using Apm.Api.IntegrationTests.Infrastructure;
using Apm.Api.Seeding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// Development seeding (AD-12, database.md §9): host groups synchronously after migrations, the module import in the
/// background through the import use case, both only in Development with Database:SeedDataOnStartup=true, idempotent.
/// </summary>
public sealed class SeedingTests(PostgresContainerFixture postgres)
{
    private static readonly Dictionary<string, string> SeedOn = new() { ["Database:SeedDataOnStartup"] = "true" };

    private const string SeededGroups = """
        SELECT count(*) FROM host_groups
        WHERE created_by = '00000000-0000-0000-0000-000000000001' AND NOT is_archived
          AND ((name = 'web' AND description = 'Web servers')
            OR (name = 'database' AND description = 'Database servers')
            OR (name = 'monitoring' AND description = 'Monitoring servers'))
        """;

    private const string SeedGroupEvents = """
        SELECT count(*) FROM audit_events
        WHERE action = 'host_group.created' AND actor_id IS NULL AND entity_type = 'host_group'
          AND details->>'name' IN ('web', 'database', 'monitoring')
        """;

    private const string SystemImports = "SELECT count(*) FROM audit_events WHERE action = 'module.imported' AND actor_id IS NULL";

    private static Action<IServiceCollection> FastRetry(int attempts = 6) =>
        services => services.Configure<ModuleCatalogSeedingOptions>(o =>
        {
            o.MaxAttempts = attempts;
            o.RetryDelay = TimeSpan.FromMilliseconds(50);
        });

    private static async Task WaitForAsync(Func<Task<bool>> condition, string what)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!await condition())
        {
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(30), "Timed out waiting for " + what);
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private static Task WaitForLogAsync(ApiFactory factory, LogLevel level, string text) =>
        WaitForAsync(
            () => Task.FromResult(factory.Logs.Entries.Any(e => e.Level == level && e.Message.Contains(text, StringComparison.Ordinal))),
            $"log '{text}'");

    [Fact]
    public async Task Flag_on_seeds_three_groups_and_imports_the_catalog_in_the_background_as_system()
    {
        await using var host = await ModuleHost.StartAsync(postgres, SeedOn);

        // Host groups are there as soon as the host has started (synchronous part).
        Assert.Equal(3L, await host.CountAsync("SELECT count(*) FROM host_groups"));
        Assert.Equal(3L, await host.CountAsync(SeededGroups));
        Assert.Equal(3L, await host.CountAsync(SeedGroupEvents));

        await WaitForAsync(async () => await host.CountAsync(SystemImports) == 1, "the background import");
        Assert.Equal(21L, await host.CountAsync("SELECT count(*) FROM module_definitions WHERE is_enabled"));
        Assert.Equal(1L, await host.CountAsync(
            SystemImports + " AND entity_id = '*' AND details = '{\"imported\": 21, \"ansibleCore\": \"2.22.0\"}'::jsonb"));
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE actor_id IS NOT NULL"));
        Assert.Equal(1, host.Tooling.Calls);
    }

    [Fact]
    public async Task A_restart_neither_duplicates_groups_nor_imports_again()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var first = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString))
        {
            await WaitForAsync(async () => await first.CountAsync(SystemImports) == 1, "the first background import");
        }

        await using var second = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString);
        await WaitForLogAsync(second.Factory, LogLevel.Information, "the module catalog is not empty; no import");

        Assert.Equal(3L, await second.CountAsync("SELECT count(*) FROM host_groups"));
        Assert.Equal(3L, await second.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'host_group.created'"));
        Assert.Equal(1L, await second.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.imported'"));
        Assert.Equal(0, second.Tooling.Calls);
    }

    [Fact]
    public async Task Archived_and_disabled_state_survives_a_restart()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var first = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString))
        {
            await WaitForAsync(async () => await first.CountAsync(SystemImports) == 1, "the first background import");
            await Db.ExecuteAsync(connectionString, "UPDATE host_groups SET is_archived = true WHERE name = 'web'");
            await Db.ExecuteAsync(connectionString, "UPDATE module_definitions SET is_enabled = false WHERE fqcn = 'ansible.builtin.shell'");
        }

        await using var second = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString);
        await WaitForLogAsync(second.Factory, LogLevel.Information, "the module catalog is not empty; no import");

        Assert.Equal(1L, await second.CountAsync("SELECT count(*) FROM host_groups WHERE name = 'web' AND is_archived"));
        Assert.Equal(3L, await second.CountAsync("SELECT count(*) FROM host_groups"));
        Assert.Equal(0L, await second.CountAsync("SELECT count(*) FROM module_definitions WHERE fqcn = 'ansible.builtin.shell' AND is_enabled"));
    }

    [Fact]
    public async Task Only_missing_groups_are_inserted()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var migrate = new ApiFactory(connectionString))
        {
            _ = migrate.Server;
        }

        await Db.ExecuteAsync(connectionString, """
            INSERT INTO host_groups (id, name, description, created_by)
            VALUES ('00000000-0000-0000-0000-00000000aa01', 'database', 'Our DBs', '00000000-0000-0000-0000-000000000001')
            """);

        await using var host = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString);

        Assert.Equal(3L, await host.CountAsync("SELECT count(*) FROM host_groups"));
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM host_groups WHERE name = 'database' AND description = 'Our DBs'"));
        Assert.Equal(2L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'host_group.created' AND actor_id IS NULL"));
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE details->>'name' = 'database'"));
    }

    [Fact]
    public async Task Retries_on_unavailable_then_succeeds_on_the_third_attempt()
    {
        var tooling = new StubToolingHandler { FailuresBeforeSuccess = 2, FailWith = HttpStatusCode.ServiceUnavailable };
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(
            connectionString, settings: SeedOn, tooling: tooling, configureServices: FastRetry());
        _ = factory.Server;

        await WaitForAsync(async () => await Db.ScalarAsync<long>(connectionString, SystemImports) == 1, "the retried import");

        Assert.Equal(3, tooling.Calls);
        Assert.Equal(21L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM module_definitions"));
        Assert.Contains(factory.Logs.Entries, e => e.Message.Contains("attempt 2/6 failed (ansible_service_unavailable)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Timeouts_are_retried_too()
    {
        var tooling = new StubToolingHandler { FailuresBeforeSuccess = 1, FailWith = HttpStatusCode.GatewayTimeout };
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(connectionString, settings: SeedOn, tooling: tooling, configureServices: FastRetry());
        _ = factory.Server;

        await WaitForAsync(async () => await Db.ScalarAsync<long>(connectionString, SystemImports) == 1, "the retried import");

        Assert.Equal(2, tooling.Calls);
    }

    [Fact]
    public async Task An_unreachable_tooling_gives_up_after_6_attempts_with_a_warning_and_the_api_keeps_running()
    {
        var tooling = new StubToolingHandler { Unreachable = true };
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(connectionString, settings: SeedOn, tooling: tooling, configureServices: FastRetry());
        using var client = factory.CreateClient();

        await WaitForLogAsync(factory, LogLevel.Warning, "module import failed on attempt 6 (ansible_service_unavailable)");

        Assert.Equal(6, tooling.Calls);
        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM module_definitions"));
        Assert.Equal(3L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM host_groups"));
    }

    [Fact]
    public async Task Any_other_failure_is_not_retried()
    {
        var tooling = new StubToolingHandler { AnsibleCore = "2.23.0" };
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(connectionString, settings: SeedOn, tooling: tooling, configureServices: FastRetry());
        _ = factory.Server;

        await WaitForLogAsync(factory, LogLevel.Warning, "module import failed on attempt 1 (module_import_failed)");

        Assert.Equal(1, tooling.Calls);
        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM audit_events WHERE action = 'module.imported'"));
    }

    [Fact]
    public async Task The_seeding_import_rechecks_inside_the_import_lock_and_skips_when_an_import_committed_meanwhile()
    {
        // Same constant as ModuleRepository.ImportLockKey (transaction-scoped advisory lock of the module import).
        const long ImportLockKey = 0x41504D_0001;
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var migrate = new ApiFactory(connectionString))
        {
            _ = migrate.Server;
        }

        await using var held = await HeldLock.AcquireAsync(connectionString, "SELECT pg_advisory_xact_lock(@key)", ("key", ImportLockKey));
        await using var host = await ModuleHost.StartAsync(postgres, SeedOn, connectionString: connectionString);

        // The seeding passed its pre-check (empty catalog), called the tooling and now waits for the import lock …
        await held.WaitForWaitersAsync(1);
        Assert.Equal(1, host.Tooling.Calls);

        // … while "an Admin import" commits a catalog together with the lock release.
        await held.ExecuteAsync("""
            INSERT INTO module_definitions (fqcn, short_description, options_schema, ansible_version)
            VALUES ('ansible.builtin.ping', 'Try to connect', '{}'::jsonb, '2.22.0')
            """);
        await held.ReleaseAsync();

        await WaitForLogAsync(host.Factory, LogLevel.Information, "the module catalog is not empty; no import");
        Assert.Equal(1L, await host.CountAsync("SELECT count(*) FROM module_definitions"));
        Assert.Equal(0L, await host.CountAsync("SELECT count(*) FROM audit_events WHERE action = 'module.imported'"));
    }

    [Fact]
    public async Task Flag_off_seeds_nothing()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using var factory = new ApiFactory(connectionString);
        _ = factory.Server;

        await Task.Delay(500, TestContext.Current.CancellationToken);

        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM host_groups"));
        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM module_definitions"));
        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM audit_events"));
        Assert.Equal(0, factory.Tooling.Calls);
    }

    [Fact]
    public async Task The_flag_is_ignored_outside_development()
    {
        var connectionString = await postgres.CreateDatabaseAsync();
        await using (var migrate = new ApiFactory(connectionString))
        {
            _ = migrate.Server;
        }

        // Outside Development the Auth options must be valid to start (https metadata, AuthOptionsValidator).
        await using var production = new ApiFactory(
            connectionString,
            environment: "Production",
            settings: new Dictionary<string, string>(SeedOn)
            {
                ["Auth:MetadataAddress"] = "https://keycloak.example.test/realms/apm/.well-known/openid-configuration",
            });
        using var client = production.CreateClient();
        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        await Task.Delay(500, TestContext.Current.CancellationToken);

        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM host_groups"));
        Assert.Equal(0L, await Db.ScalarAsync<long>(connectionString, "SELECT count(*) FROM module_definitions"));
        Assert.Equal(0, production.Tooling.Calls);
    }
}
