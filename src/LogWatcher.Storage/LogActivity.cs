using LogWatcher.Core;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>
/// Answers questions about what an app has logged lately.
/// </summary>
public sealed class LogActivity(NpgsqlDataSource dataSource)
{
    /// <summary>Finds the time of the last line from an app.</summary>
    /// <returns>Null if there are no lines from it at all.</returns>
    public async Task<DateTimeOffset?> GetLastTimeAsync(
        string source, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        // Lines from the future are ignored. A clock that was wrong once would hide that the app is quiet now.
        await using var command = dataSource.CreateCommand(
            "select timestamp from logs where source = $1 and timestamp <= $2 order by timestamp desc limit 1");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = source });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = now.UtcDateTime });

        return await command.ExecuteScalarAsync(cancellationToken) is DateTime time ? time : null;
    }

    /// <summary>Counts the lines from an app that are errors or worse.</summary>
    public async Task<long> CountErrorsAsync(
        string source, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("""
            select count(*) from logs
            where source = $1 and timestamp > $2 and timestamp <= $3 and severity >= $4
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = source });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = from.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = to.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)LogSeverity.Error });

        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
