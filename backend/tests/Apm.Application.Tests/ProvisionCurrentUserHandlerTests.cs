using Apm.Application.Common.Exceptions;
using Apm.Application.Features.Users.ProvisionCurrentUser;
using Apm.Application.Interfaces;
using Apm.Domain.Entities;

namespace Apm.Application.Tests;

/// <summary>Provisioning use case with hand-written fakes (authentication.md §4.1).</summary>
public class ProvisionCurrentUserHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private static readonly ExternalIdentity Token = new("https://idp", "sub-1", "Anna", "anna@apm.local", ["Author"]);

    [Fact]
    public async Task First_request_creates_user_and_identity_in_one_save()
    {
        var store = new FakeStore();
        var handler = store.CreateHandler();

        var result = await handler.HandleAsync(Token, TestContext.Current.CancellationToken);

        var user = Assert.Single(store.Added);
        Assert.Equal(1, store.Saves);
        Assert.Equal(["Author"], result.Roles);
        Assert.Equal(("https://idp", "sub-1"), (Assert.Single(user.Identities).Issuer, user.Identities.Single().Subject));
    }

    [Fact]
    public async Task Existing_identity_with_unchanged_profile_writes_nothing()
    {
        var existing = User.Create("https://idp", "sub-1", "Anna", "anna@apm.local", ["Author"], Now.AddMinutes(-1));
        var store = new FakeStore { Existing = existing };

        var result = await store.CreateHandler().HandleAsync(Token, TestContext.Current.CancellationToken);

        Assert.Same(existing, store.Found);
        Assert.Empty(store.Added);
        Assert.Equal(0, store.Saves);
        Assert.Equal("Anna", result.DisplayName);
    }

    [Fact]
    public async Task Changed_roles_are_written_before_returning()
    {
        var existing = User.Create("https://idp", "sub-1", "Anna", "anna@apm.local", ["Author"], Now.AddMinutes(-1));
        var store = new FakeStore { Existing = existing };

        var result = await store.CreateHandler().HandleAsync(Token with { Roles = ["Author", "Reviewer"] }, TestContext.Current.CancellationToken);

        Assert.Equal(1, store.Saves);
        Assert.Equal(["Author", "Reviewer"], result.Roles);
        Assert.Equal(["Author", "Reviewer"], existing.Roles);
    }

    [Fact]
    public async Task Concurrent_first_request_clears_the_tracker_and_uses_the_competing_identity()
    {
        var winner = User.Create("https://idp", "sub-1", "Anna", "anna@apm.local", ["Author"], Now);
        var store = new FakeStore { FailFirstSaveWith = "user_identities_issuer_subject_uq", AfterClear = winner };

        var result = await store.CreateHandler().HandleAsync(Token, TestContext.Current.CancellationToken);

        Assert.Equal(1, store.Clears);
        Assert.Empty(store.Added); // our user was discarded
        Assert.Same(winner, store.Found);
        Assert.Equal(winner.Id, result.Id);
        Assert.Equal(1, store.Saves); // only the failed insert; the winner's profile is current
    }

    [Fact]
    public async Task Other_unique_violations_are_not_swallowed()
    {
        var store = new FakeStore { FailFirstSaveWith = "something_else_uq" };

        await Assert.ThrowsAsync<UniqueConstraintViolationException>(
            () => store.CreateHandler().HandleAsync(Token, TestContext.Current.CancellationToken));
        Assert.Equal(0, store.Clears);
    }

    [Fact]
    public async Task Missing_identity_after_conflict_is_an_error()
    {
        var store = new FakeStore { FailFirstSaveWith = "user_identities_issuer_subject_uq" };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CreateHandler().HandleAsync(Token, TestContext.Current.CancellationToken));
    }

    private sealed class FakeStore : IUserRepository, IUnitOfWork
    {
        public User? Existing { get; set; }
        public User? AfterClear { get; set; }
        public string? FailFirstSaveWith { get; set; }
        public List<User> Added { get; } = [];
        public User? Found { get; private set; }
        public int Saves { get; private set; }
        public int Clears { get; private set; }

        public ProvisionCurrentUserHandler CreateHandler() => new(this, this, new FixedTime());

        public Task<User?> FindByIdentityAsync(string issuer, string subject, CancellationToken cancellationToken)
        {
            Found = Clears > 0 ? AfterClear : Existing;
            return Task.FromResult(Found);
        }

        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(User user) => Added.Add(user);

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            Saves++;
            if (Saves == 1 && FailFirstSaveWith is not null)
            {
                throw new UniqueConstraintViolationException(FailFirstSaveWith);
            }

            return Task.CompletedTask;
        }

        public void ClearChanges()
        {
            Clears++;
            Added.Clear();
        }

        // Provisioning uses single SaveChangesAsync transactions only.
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
