using System.Diagnostics;
using Npgsql;

namespace Apm.Api.IntegrationTests.Infrastructure;

/// <summary>
/// A lock held by the test in its own transaction, used to order concurrent requests deterministically: start a request,
/// wait until PostgreSQL reports it waiting for the lock, start the next one, then release. Row-lock waiters are served
/// in arrival order. A request that does not take the lock never waits, so <see cref="WaitForWaitersAsync"/> times out –
/// which proves that the code under test locks.
/// </summary>
public sealed class HeldLock : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private HeldLock(string connectionString, NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        ConnectionString = connectionString;
        _connection = connection;
        _transaction = transaction;
    }

    public string ConnectionString { get; }

    /// <summary>Opens a transaction and runs <paramref name="lockSql"/> (e.g. <c>SELECT … FOR UPDATE</c>) in it.</summary>
    public static async Task<HeldLock> AcquireAsync(string connectionString, string lockSql, params (string Name, object Value)[] parameters)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await ExecuteAsync(connection, transaction, lockSql, parameters);
        return new HeldLock(connectionString, connection, transaction);
    }

    /// <summary>Runs more SQL in the lock's transaction; its effects become visible when the lock is released.</summary>
    public Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        => ExecuteAsync(_connection, _transaction, sql, parameters);

    /// <summary>Waits until exactly <paramref name="count"/> other sessions of this database wait for a lock.</summary>
    public async Task WaitForWaitersAsync(int count)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            var waiting = await Db.ScalarAsync<long>(ConnectionString, """
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock' AND pid <> pg_backend_pid()
                """);
            if (waiting == count)
            {
                return;
            }

            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), $"Expected {count} session(s) waiting for the lock, saw {waiting}.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Commits, which releases the lock (and publishes what <see cref="ExecuteAsync(string, ValueTuple{string, object}[])"/> wrote).</summary>
    public Task ReleaseAsync() => _transaction.CommitAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
