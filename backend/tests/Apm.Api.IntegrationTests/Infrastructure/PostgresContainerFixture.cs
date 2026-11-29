using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(Apm.Api.IntegrationTests.Infrastructure.PostgresContainerFixture))]

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>One <c>postgres:18.7</c> container (the compose tag) for the test assembly; every API host gets its own empty database and migrates it on startup.</summary>
public sealed class PostgresContainerFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18.7").Build();

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"api_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await command.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { Database = name }.ConnectionString;
    }
}
