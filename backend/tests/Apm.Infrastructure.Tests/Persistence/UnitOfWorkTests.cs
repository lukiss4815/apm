using System.Text.Json.Nodes;
using Apm.Application.Common.Exceptions;
using Apm.Domain;
using Apm.Domain.Entities;
using Apm.Infrastructure.Persistence;
using Apm.Infrastructure.Persistence.Repositories;
using Apm.Infrastructure.Tests.Database;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Tests.Persistence;

/// <summary>
/// Error translation of the unit of work against the migrated database (architecture.md §2.2, api.md §6.2, open item #10):
/// from <c>SaveChangesAsync</c> and from the <c>COMMIT</c> of an explicit transaction (deferred constraints).
/// </summary>
public sealed class UnitOfWorkTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static async Task<(AppDbContext Db, User Author, HostGroup Group)> SeedAsync(string connectionString)
    {
        var db = PostgresFixture.CreateDbContext(connectionString);
        var author = User.Create("https://idp.test", "sub-" + Guid.NewGuid().ToString("N"), "Anna", null, [AppRoles.Author], Now);
        db.Users.Add(author);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken); // the user id is generated on add
        var group = HostGroup.Create("web", null, author.Id, Now);
        db.HostGroups.Add(group);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO module_definitions (fqcn, short_description, options_schema, ansible_version) VALUES ('ansible.builtin.command', 'Run', '{{}}', '2.22.0')",
            TestContext.Current.CancellationToken);
        return (db, author, group);
    }

    private static (Playbook Playbook, PlaybookVersion Version) NewPlaybook(AppDbContext db, User author, HostGroup group, string name = "Install nginx")
    {
        var playbook = Playbook.Create(author.Id, name, null, Now);
        var version = PlaybookVersion.CreateFirst(playbook.Id, author.Id, [group.Id], Now);
        new PlaybookRepository(db).Add(playbook);
        new PlaybookVersionRepository(db).Add(version);
        return (playbook, version);
    }

    [Fact]
    public async Task Check_constraint_violation_becomes_DatabaseCheckViolationException_and_nothing_is_stored()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var (db, author, group) = await SeedAsync(connectionString);
        await using var _ = db;

        // Created without level 1: a blank name only the CHECK constraint rejects.
        NewPlaybook(db, author, group, name: "   ");

        var ex = await Assert.ThrowsAsync<DatabaseCheckViolationException>(() => new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("playbooks_name_not_blank", ex.ConstraintName);
        await using var check = PostgresFixture.CreateDbContext(connectionString);
        Assert.Equal(0, await check.Playbooks.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await check.PlaybookVersions.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Trigger_error_becomes_DatabaseTriggerException_with_the_trigger_function()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var (db, author, group) = await SeedAsync(connectionString);
        await using var _ = db;
        var (playbook, v1) = NewPlaybook(db, author, group);
        await new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken);
        playbook.Archive(Now);
        await new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken);

        // A new version of an archived playbook: the BEFORE INSERT trigger rejects it (SQLSTATE 23514, no constraint name).
        new PlaybookVersionRepository(db).Add(PlaybookVersion.CreateDraftFrom(v1, 2, author.Id, _ => true, Now));
        var ex = await Assert.ThrowsAsync<DatabaseTriggerException>(() => new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("trg_playbook_versions_guard", ex.TriggerFunction);
    }

    [Fact]
    public async Task Stale_row_version_becomes_ConcurrencyConflictException()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var (db, author, group) = await SeedAsync(connectionString);
        await using var _ = db;
        var (_, version) = NewPlaybook(db, author, group);
        await new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var first = PostgresFixture.CreateDbContext(connectionString);
        await using var second = PostgresFixture.CreateDbContext(connectionString);
        var a = (await new PlaybookVersionRepository(first).GetAsync(version.Id, withContent: true, tracked: true, TestContext.Current.CancellationToken))!;
        var b = (await new PlaybookVersionRepository(second).GetAsync(version.Id, withContent: true, tracked: true, TestContext.Current.CancellationToken))!;
        Assert.Equal(a.RowVersion, b.RowVersion);

        // Both change only a task list; only updated_at is forced on the version row, which is enough to change xmin.
        Save(first, a, "First");
        await new UnitOfWork(first).SaveChangesAsync(TestContext.Current.CancellationToken);
        Save(second, b, "Second");

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => new UnitOfWork(second).SaveChangesAsync(TestContext.Current.CancellationToken));

        static void Save(AppDbContext context, PlaybookVersion version, string name)
        {
            var repository = new PlaybookVersionRepository(context);
            var expected = version.RowVersion;
            var changes = version.ReplaceContent(version.Become, version.GatherFacts, version.OrderedGroupIds,
                [new TaskContent(null, name, "ansible.builtin.command", new JsonObject { ["cmd"] = "id" }, null, null, false)], Now);
            repository.TrackAdded(changes);
            repository.MarkSaved(version, expected);
        }
    }

    [Fact]
    public async Task Zero_row_update_of_an_entity_without_a_concurrency_token_is_not_a_concurrency_conflict()
    {
        // Only playbook versions carry a token (xmin). A 0-row UPDATE of anything else is a bug → stays a 500, not a 409.
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var (db, author, _) = await SeedAsync(connectionString);
        await using var _ = db;
        var ghost = HostGroup.Create("ghost", "never stored", author.Id, Now);
        db.HostGroups.Update(ghost); // tracked as Modified → UPDATE … WHERE id = <unknown> affects 0 rows

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.IsNotType<ConcurrencyConflictException>(ex);
        Assert.IsType<DbUpdateConcurrencyException>(ex);
    }

    [Fact]
    public async Task Deferred_unique_violation_raised_at_commit_becomes_UniqueConstraintViolationException()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        var (db, author, group) = await SeedAsync(connectionString);
        await using var _ = db;
        var (_, version) = NewPlaybook(db, author, group);
        await new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken);
        var unitOfWork = new UnitOfWork(db);

        await using var transaction = await unitOfWork.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO playbook_tasks (id, version_id, position, name, module_fqcn)
            VALUES ({Guid.NewGuid()}, {version.Id}, 1, 'A', 'ansible.builtin.command'),
                   ({Guid.NewGuid()}, {version.Id}, 1, 'B', 'ansible.builtin.command')
            """,
            TestContext.Current.CancellationToken); // accepted: the position constraint is DEFERRABLE INITIALLY DEFERRED

        var ex = await Assert.ThrowsAsync<UniqueConstraintViolationException>(() => transaction.CommitAsync(TestContext.Current.CancellationToken));

        Assert.Equal("playbook_tasks_position_uq", ex.ConstraintName);
        await using var check = PostgresFixture.CreateDbContext(connectionString);
        Assert.Equal(0, await check.PlaybookTasks.CountAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("PL/pgSQL function trg_pvtg_group_active() line 4 at RAISE", "trg_pvtg_group_active")]
    [InlineData("PL/pgSQL function trg_playbook_versions_guard() line 22 at RAISE\nSQL statement \"…\"", "trg_playbook_versions_guard")]
    [InlineData("SQL statement \"SELECT 1\"", null)]
    [InlineData(null, null)]
    public void Trigger_function_is_read_from_where(string? where, string? expected)
        => Assert.Equal(expected, UnitOfWork.TriggerFunctionOf(where));
}
