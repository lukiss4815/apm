using Npgsql;

namespace Apm.Infrastructure.Tests.Database;

/// <summary>
/// database.md §7: the migrated database (A) must be equivalent to agent-docs/reference/schema.sql (B), compared from
/// the catalogs. Any difference fails the test with the full list of differences.
/// </summary>
public sealed class SchemaEquivalenceTests(PostgresFixture postgres)
{
    private const string PublicTables = """
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname <> '__EFMigrationsHistory'
        """;

    private static readonly (string Aspect, string Sql)[] Aspects =
    [
        ("table", $"SELECT c.relname {PublicTables}"),
        ("column", $"""
            SELECT c.relname || '.' || a.attname || ' ' || format_type(a.atttypid, a.atttypmod)
                   || CASE WHEN a.attnotnull THEN ' NOT NULL' ELSE ' NULL' END
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind = 'r' AND c.relname <> '__EFMigrationsHistory'
              AND a.attnum > 0 AND NOT a.attisdropped
            """),
        ("default", """
            SELECT c.relname || '.' || a.attname || ' DEFAULT ' || pg_get_expr(d.adbin, d.adrelid)
            FROM pg_attrdef d
            JOIN pg_attribute a ON a.attrelid = d.adrelid AND a.attnum = d.adnum
            JOIN pg_class c ON c.oid = d.adrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname <> '__EFMigrationsHistory' AND a.attname <> 'id'
            """),
        ("constraint", """
            SELECT rel.relname || ' ' || con.conname || ' [' || con.contype::text || '] ' || pg_get_constraintdef(con.oid)
                   || ' deferrable=' || con.condeferrable || ' deferred=' || con.condeferred
            FROM pg_constraint con
            JOIN pg_class rel ON rel.oid = con.conrelid
            JOIN pg_namespace n ON n.oid = rel.relnamespace
            WHERE n.nspname = 'public' AND rel.relname <> '__EFMigrationsHistory'
            """),
        ("index", """
            SELECT indexname || ': ' || indexdef
            FROM pg_indexes
            WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory'
            """),
        ("trigger", """
            SELECT c.relname || ' ' || t.tgname || ': ' || pg_get_triggerdef(t.oid)
            FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND NOT t.tgisinternal
            """),
        ("function", """
            SELECT p.proname || '(' || pg_get_function_identity_arguments(p.oid) || ')'
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
            """),
        ("function definition", """
            SELECT pg_get_functiondef(p.oid)
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'public'
            """),
    ];

    [Fact]
    public async Task Migrated_schema_is_equivalent_to_reference_schema()
    {
        var migratedDb = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var referenceDb = await postgres.CreateDatabaseAsync(SchemaSource.Reference);
        var differences = new List<string>();

        foreach (var (aspect, sql) in Aspects)
        {
            var migrated = await QueryAsync(migratedDb, sql);
            var reference = await QueryAsync(referenceDb, sql);

            Assert.NotEmpty(reference);
            differences.AddRange(reference.Except(migrated).Select(x => $"{aspect} missing in migrated DB:   {x}"));
            differences.AddRange(migrated.Except(reference).Select(x => $"{aspect} unexpected in migrated DB: {x}"));
        }

        Assert.True(differences.Count == 0, "Schema differences:\n" + string.Join("\n", differences));
    }

    [Fact]
    public async Task Id_columns_have_no_default_in_migrated_database_and_gen_random_uuid_in_reference()
    {
        const string sql = """
            SELECT c.relname || '.id ' || coalesce(pg_get_expr(d.adbin, d.adrelid), '<none>')
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE n.nspname = 'public' AND c.relkind = 'r' AND a.attname = 'id'
            """;

        var migrated = await QueryAsync(await postgres.CreateDatabaseAsync(SchemaSource.Migrated), sql);
        var reference = await QueryAsync(await postgres.CreateDatabaseAsync(SchemaSource.Reference), sql);

        Assert.Equal(9, reference.Count);
        Assert.All(reference, x => Assert.EndsWith(".id gen_random_uuid()", x, StringComparison.Ordinal));
        Assert.Equal(reference.Select(x => x.Replace("gen_random_uuid()", "<none>", StringComparison.Ordinal)).Order(), migrated.Order());
    }

    private static async Task<List<string>> QueryAsync(string connectionString, string sql)
    {
        var result = new List<string>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }
}
