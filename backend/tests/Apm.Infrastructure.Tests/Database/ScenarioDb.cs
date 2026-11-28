using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Apm.Infrastructure.Tests.Database;

/// <summary>Expected failure of an ERR step: the exact SQLSTATE plus the constraint name or the trigger message.</summary>
public sealed record Expected(string SqlState, string? ConstraintName, string? MessageContains)
{
    /// <summary>CHECK constraint violation (23514) of exactly this constraint.</summary>
    public static Expected Check(string constraint) => new(PostgresErrorCodes.CheckViolation, constraint, null);

    /// <summary>Trigger rejection: triggers raise <c>check_violation</c> (23514) with this message (and no constraint name).</summary>
    public static Expected Trigger(string message) => new(PostgresErrorCodes.CheckViolation, null, message);

    /// <summary>Unique violation (23505) of exactly this index or constraint.</summary>
    public static Expected Unique(string index) => new(PostgresErrorCodes.UniqueViolation, index, null);

    public override string ToString()
        => $"SQLSTATE {SqlState}" + (ConstraintName is null ? string.Empty : $", constraint {ConstraintName}")
           + (MessageContains is null ? string.Empty : $", message containing \"{MessageContains}\"");
}

/// <summary>
/// SQL-level scenario runner for database.md §8. Every statement runs in its own transaction (autocommit), so a failed
/// step does not affect the next one. Ids are always supplied explicitly (the migrated database has no id defaults).
/// </summary>
public sealed class ScenarioDb(string connectionString) : IAsyncDisposable
{
    public const string Issuer = "https://idp.test/realms/apm";

    // Seed users of database.md §8.
    public static readonly Guid Author = new("10000000-0000-0000-0000-000000000001");
    public static readonly Guid Reviewer = new("10000000-0000-0000-0000-000000000002");
    public static readonly Guid Lead = new("10000000-0000-0000-0000-000000000003");
    public static readonly Guid Author2 = new("10000000-0000-0000-0000-000000000004");
    public static readonly Guid Admin = new("10000000-0000-0000-0000-000000000005");

    public const string Module = "ansible.builtin.copy";

    private NpgsqlConnection? _connection;

    public static async Task<ScenarioDb> OpenAsync(PostgresFixture postgres, SchemaSource source)
    {
        var db = new ScenarioDb(await postgres.CreateDatabaseAsync(source));
        db._connection = new NpgsqlConnection(db.ConnectionString);
        await db._connection.OpenAsync(TestContext.Current.CancellationToken);
        await db.SeedAsync();
        return db;
    }

    public string ConnectionString { get; } = connectionString;

    private NpgsqlConnection Connection => _connection ?? throw new InvalidOperationException("Not opened.");

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    /// <summary>Step that must succeed.</summary>
    public async Task Ok(string step, string sql)
    {
        try
        {
            await ExecuteAsync(sql);
        }
        catch (PostgresException ex)
        {
            Assert.Fail($"[{step}] expected OK but failed with SQLSTATE {ex.SqlState} ({ex.ConstraintName}): {ex.MessageText}");
        }
    }

    /// <summary>Step that must fail with exactly the expected SQLSTATE and constraint name / trigger message.</summary>
    public async Task Err(string step, string sql, Expected expected)
    {
        PostgresException? error = null;
        try
        {
            await ExecuteAsync(sql);
        }
        catch (PostgresException ex)
        {
            error = ex;
        }

        Assert.True(error is not null, $"[{step}] expected ERR ({expected}) but the statement succeeded.");
        var actual = $"SQLSTATE {error.SqlState}, constraint {error.ConstraintName ?? "<none>"}, message \"{error.MessageText}\"";
        Assert.True(error.SqlState == expected.SqlState, $"[{step}] expected {expected} but got {actual}.");
        if (expected.ConstraintName is not null)
        {
            Assert.True(error.ConstraintName == expected.ConstraintName, $"[{step}] expected {expected} but got {actual}.");
        }

        if (expected.MessageContains is not null)
        {
            Assert.True(
                error.MessageText.Contains(expected.MessageContains, StringComparison.Ordinal),
                $"[{step}] expected {expected} but got {actual}.");
        }
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = new NpgsqlCommand(sql, Connection);
        var result = await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
        return (T)result!;
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, Connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>SHA-256 of the UTF-8 text, lowercase hex – the way the backend hashes YAML.</summary>
    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Single-quoted SQL literal (test-controlled values only).</summary>
    public static string Lit(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    // ---------------------------------------------------------------- setup helpers (must succeed)

    public Task CreateGroupAsync(Guid id, string name)
        => ExecuteAsync($"INSERT INTO host_groups (id, name, created_by) VALUES ('{id}', {Lit(name)}, '{Admin}')");

    public Task CreatePlaybookAsync(Guid id, Guid owner, string name = "Playbook")
        => ExecuteAsync($"INSERT INTO playbooks (id, owner_id, name) VALUES ('{id}', '{owner}', {Lit(name)})");

    public Task CreateDraftAsync(Guid id, Guid playbook, int number, Guid author, Guid? parent = null)
        => ExecuteAsync(DraftSql(id, playbook, number, author, parent));

    public static string DraftSql(Guid id, Guid playbook, int number, Guid author, Guid? parent = null)
        => "INSERT INTO playbook_versions (id, playbook_id, version_number, parent_version_id, created_by) "
           + $"VALUES ('{id}', '{playbook}', {number}, {(parent is null ? "NULL" : $"'{parent}'")}, '{author}')";

    public Task AddTaskAsync(Guid id, Guid version, int position, string name = "Copy file")
        => ExecuteAsync(TaskSql(id, version, position, name));

    public static string TaskSql(Guid id, Guid version, int position, string name = "Copy file", string condition = "NULL, NULL, NULL")
        => "INSERT INTO playbook_tasks (id, version_id, position, name, module_fqcn, params, when_fact, when_operator, when_value) "
           + $"VALUES ('{id}', '{version}', {position}, {Lit(name)}, '{Module}', '{{\"dest\": \"/tmp/x\"}}'::jsonb, {condition})";

    public Task AddTargetAsync(Guid version, Guid group, int position)
        => ExecuteAsync(TargetSql(version, group, position));

    public static string TargetSql(Guid version, Guid group, int position)
        => $"INSERT INTO playbook_version_target_groups (version_id, group_id, position) VALUES ('{version}', '{group}', {position})";

    public static string RunSql(Guid id, Guid version, Guid createdBy, string tool, string yaml, bool success = true)
        => "INSERT INTO validation_runs (id, version_id, tool, success, yaml_sha256, created_by) "
           + $"VALUES ('{id}', '{version}', '{tool}', {(success ? "true" : "false")}, '{Sha256(yaml)}', '{createdBy}')";

    /// <summary>Successful syntax-check and ansible-lint runs by the author on exactly this YAML.</summary>
    public async Task RecordPassingRunsAsync(Guid version, Guid author, string yaml)
    {
        await ExecuteAsync(RunSql(Guid.NewGuid(), version, author, "syntax-check", yaml));
        await ExecuteAsync(RunSql(Guid.NewGuid(), version, author, "ansible-lint", yaml));
    }

    public static string SubmitSql(Guid version, string yaml)
        => $"UPDATE playbook_versions SET status = 'InReview', generated_yaml = {Lit(yaml)}, submitted_at = now() WHERE id = '{version}'";

    public static string ReviewSql(Guid id, Guid version, Guid reviewer, string decision, string? comment = null)
        => "INSERT INTO reviews (id, version_id, reviewer_id, decision, comment) "
           + $"VALUES ('{id}', '{version}', '{reviewer}', '{decision}', {(comment is null ? "NULL" : Lit(comment))})";

    /// <summary>Draft with one task and one target group, validated and submitted (status InReview).</summary>
    public async Task CreateVersionInReviewAsync(Guid version, Guid playbook, int number, Guid author, Guid group, Guid? parent = null)
    {
        var yaml = $"- name: version {version}\n";
        await CreateDraftAsync(version, playbook, number, author, parent);
        await AddTaskAsync(Guid.NewGuid(), version, 1);
        await AddTargetAsync(version, group, 1);
        await RecordPassingRunsAsync(version, author, yaml);
        await ExecuteAsync(SubmitSql(version, yaml));
    }

    public Task<string> StatusAsync(Guid version) => ScalarAsync<string>($"SELECT status FROM playbook_versions WHERE id = '{version}'");

    private async Task SeedAsync()
    {
        await ExecuteAsync($"""
            INSERT INTO users (id, display_name, email, roles) VALUES
              ('{Author}',   'Anna Author',   'author@apm.local',   ARRAY['Author']),
              ('{Reviewer}', 'Rita Reviewer', 'reviewer@apm.local', ARRAY['Reviewer']),
              ('{Lead}',     'Lee Lead',      'lead@apm.local',     ARRAY['Author', 'Reviewer']),
              ('{Author2}',  'Bob Author',    'author2@apm.local',  ARRAY['Author']),
              ('{Admin}',    'Ada Admin',     'admin@apm.local',    ARRAY['Admin', 'Author', 'Reviewer']);
            INSERT INTO user_identities (id, user_id, issuer, subject) VALUES
              ('20000000-0000-0000-0000-000000000001', '{Author}',   '{Issuer}', 'sub-author'),
              ('20000000-0000-0000-0000-000000000002', '{Reviewer}', '{Issuer}', 'sub-reviewer'),
              ('20000000-0000-0000-0000-000000000003', '{Lead}',     '{Issuer}', 'sub-lead'),
              ('20000000-0000-0000-0000-000000000004', '{Author2}',  '{Issuer}', 'sub-author2'),
              ('20000000-0000-0000-0000-000000000005', '{Admin}',    '{Issuer}', 'sub-admin');
            INSERT INTO module_definitions (fqcn, short_description, options_schema, ansible_version)
              VALUES ('{Module}', 'Copy files to remote locations', jsonb_build_object(), '2.22.0');
            """);
    }
}
