using Npgsql;

namespace LogWatcher.Api.Tests;

/// <summary>
/// Locks the logs table, so that the worker can't save anything and batches pile up behind it.
/// </summary>
public sealed class LogsLock : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;

    private LogsLock(NpgsqlConnection connection) => _connection = connection;

    public static async Task<LogsLock> TakeAsync(NpgsqlDataSource database)
    {
        var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("begin; lock table logs", connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return new LogsLock(connection);
    }

    /// <summary>Waits until the worker has taken a batch from the queue and is stuck trying to save it.</summary>
    public static async Task WaitUntilWorkerIsStuckAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("""
            select exists (
                select from pg_stat_activity
                where datname = current_database() and wait_event_type = 'Lock')
            """);
        while (await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) is not true)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    public async Task ReleaseAsync()
    {
        await using var command = new NpgsqlCommand("commit", _connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    // Closing the connection releases the lock as well, if that hasn't happened yet
    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}
