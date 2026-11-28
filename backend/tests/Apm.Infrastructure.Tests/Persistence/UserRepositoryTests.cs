using Apm.Application.Common.Exceptions;
using Apm.Domain;
using Apm.Domain.Entities;
using Apm.Infrastructure.Persistence;
using Apm.Infrastructure.Persistence.Repositories;
using Apm.Infrastructure.Tests.Database;
using Microsoft.EntityFrameworkCore;

namespace Apm.Infrastructure.Tests.Persistence;

/// <summary>Repository and unit of work against the migrated database (identity mapping, authentication.md §8).</summary>
public sealed class UserRepositoryTests(PostgresFixture postgres)
{
    private const string Issuer = "https://idp.test/realms/apm";
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Concurrent_insert_of_the_same_identity_fails_with_the_identity_index_and_leaves_no_orphan_user()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        await using var first = PostgresFixture.CreateDbContext(connectionString);
        await using var second = PostgresFixture.CreateDbContext(connectionString);

        // Both requests looked up the identity before either inserted it.
        Assert.Null(await new UserRepository(first).FindByIdentityAsync(Issuer, "sub-race", TestContext.Current.CancellationToken));
        Assert.Null(await new UserRepository(second).FindByIdentityAsync(Issuer, "sub-race", TestContext.Current.CancellationToken));

        new UserRepository(first).Add(User.Create(Issuer, "sub-race", "First", null, [AppRoles.Author], Now));
        new UserRepository(second).Add(User.Create(Issuer, "sub-race", "Second", null, [AppRoles.Author], Now));
        await new UnitOfWork(first).SaveChangesAsync(TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<UniqueConstraintViolationException>(
            () => new UnitOfWork(second).SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal("user_identities_issuer_subject_uq", ex.ConstraintName);

        await using var check = PostgresFixture.CreateDbContext(connectionString);
        Assert.Equal(2, await check.Users.CountAsync(TestContext.Current.CancellationToken)); // system user + the winner
        Assert.Equal(["First"], await check.Users.Where(u => u.Id != SystemUser.Id).Select(u => u.DisplayName)
            .ToListAsync(TestContext.Current.CancellationToken));

        // After clearing the tracker the loser resolves the winner's identity.
        new UnitOfWork(second).ClearChanges();
        var resolved = await new UserRepository(second).FindByIdentityAsync(Issuer, "sub-race", TestContext.Current.CancellationToken);
        Assert.Equal("First", resolved?.DisplayName);
    }

    [Fact]
    public async Task Identity_is_resolved_by_issuer_and_subject_never_by_email()
    {
        var connectionString = await postgres.CreateDatabaseAsync(SchemaSource.Migrated);
        await using var db = PostgresFixture.CreateDbContext(connectionString);
        var repository = new UserRepository(db);
        var user = User.Create(Issuer, "sub-1", "Anna", "anna@apm.local", [AppRoles.Author], Now);
        repository.Add(user);
        await new UnitOfWork(db).SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        Assert.Equal(user.Id, (await repository.FindByIdentityAsync(Issuer, "sub-1", TestContext.Current.CancellationToken))?.Id);
        Assert.Null(await repository.FindByIdentityAsync(Issuer, "anna@apm.local", TestContext.Current.CancellationToken));
        Assert.Null(await repository.FindByIdentityAsync("https://other.test", "sub-1", TestContext.Current.CancellationToken));

        var loaded = await repository.GetByIdAsync(user.Id, TestContext.Current.CancellationToken);
        Assert.Equal(["Author"], loaded!.Roles);
        Assert.Equal("anna@apm.local", loaded.Email);
    }
}
