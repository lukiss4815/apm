using Apm.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Apm.Infrastructure.Tests.Database.PostgresFixture))]

namespace Apm.Infrastructure.Tests.Database;

/// <summary>Which schema a scratch database is created from.</summary>
public enum SchemaSource
{
    /// <summary>The EF Core migrations of Apm.Infrastructure.</summary>
    Migrated,

    /// <summary>agent-docs/reference/schema.sql, executed as is.</summary>
    Reference,
}

/// <summary>
/// One <c>postgres:18.7</c> container (the compose tag) per test assembly with two template databases (migrated and reference).
/// Every test gets its own clone (<c>CREATE DATABASE … TEMPLATE</c>), so tests are independent.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string MigratedTemplate = "tpl_migrated";
    private const string ReferenceTemplate = "tpl_reference";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7").Build();
    private readonly SemaphoreSlim _createLock = new(1, 1);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await ExecuteAdminAsync($"CREATE DATABASE {MigratedTemplate}");
        await using (var db = CreateDbContext(ConnectionString(MigratedTemplate)))
        {
            await db.Database.MigrateAsync();
        }

        await ExecuteAdminAsync($"CREATE DATABASE {ReferenceTemplate}");
        await using (var connection = new NpgsqlConnection(ConnectionString(ReferenceTemplate)))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(await File.ReadAllTextAsync(RepositoryPaths.ReferenceSchema), connection);
            await command.ExecuteNonQueryAsync();
        }

        // Templates must have no open connections when they are cloned.
        NpgsqlConnection.ClearAllPools();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
        _createLock.Dispose();
    }

    /// <summary>Creates a fresh database from the given schema and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(SchemaSource source)
    {
        var name = $"t_{Guid.NewGuid():N}";
        var template = source == SchemaSource.Migrated ? MigratedTemplate : ReferenceTemplate;

        // Concurrent clones of the same template fail ("source database is being accessed by other users").
        await _createLock.WaitAsync();
        try
        {
            await ExecuteAdminAsync($"CREATE DATABASE {name} TEMPLATE {template}");
        }
        finally
        {
            _createLock.Release();
        }

        return ConnectionString(name);
    }

    /// <summary>Creates an empty database (no schema).</summary>
    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var name = $"e_{Guid.NewGuid():N}";
        await ExecuteAdminAsync($"CREATE DATABASE {name}");
        return ConnectionString(name);
    }

    public static AppDbContext CreateDbContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        DependencyInjection.ConfigureDbContext(options, connectionString);
        return new AppDbContext(options.Options);
    }

    private string ConnectionString(string database)
        => new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = database, Pooling = false }.ConnectionString;

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres"));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
