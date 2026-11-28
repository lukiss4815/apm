using Apm.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Apm.Infrastructure.Tests.Database;

public sealed class MigrationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Model_has_no_changes_missing_from_the_migrations()
    {
        await using var db = PostgresFixture.CreateDbContext(await postgres.CreateDatabaseAsync(SchemaSource.Migrated));

        Assert.False(db.Database.HasPendingModelChanges(), "The EF model differs from the last migration snapshot; add a migration.");
    }

    [Fact]
    public async Task System_user_is_seeded_with_constant_values()
    {
        await using var connection = new NpgsqlConnection(await postgres.CreateDatabaseAsync(SchemaSource.Migrated));
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT display_name, email IS NULL, cardinality(roles), created_at, last_seen_at IS NULL FROM users WHERE id = @id",
            connection);
        command.Parameters.AddWithValue("id", SystemUser.Id);
        await using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
        {
            Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
            Assert.Equal("APM System", reader.GetString(0));
            Assert.True(reader.GetBoolean(1));
            Assert.Equal(0, reader.GetInt32(2));
            Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), reader.GetFieldValue<DateTimeOffset>(3));
            Assert.True(reader.GetBoolean(4));
        }

        // The system user is an internal identity without a user_identities row (database.md §9).
        Assert.Equal(0L, await CountIdentitiesAsync(connection));
    }

    [Fact]
    public async Task Down_removes_triggers_functions_and_tables()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        await using (var db = PostgresFixture.CreateDbContext(connectionString))
        {
            await db.GetService<IMigrator>().MigrateAsync(Migration.InitialDatabase, TestContext.Current.CancellationToken);
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0L, await ScalarAsync(connection,
            "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
            + "WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname <> '__EFMigrationsHistory'"));
        Assert.Equal(0L, await ScalarAsync(connection,
            "SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'public'"));
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal"));
    }

    [Fact]
    public async Task Migrations_apply_to_an_empty_database()
    {
        await using var db = PostgresFixture.CreateDbContext(await postgres.CreateEmptyDatabaseAsync());

        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
    }

    private static Task<long> CountIdentitiesAsync(NpgsqlConnection connection)
        => ScalarAsync(connection, "SELECT count(*) FROM user_identities");

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }
}
