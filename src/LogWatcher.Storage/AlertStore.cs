using Npgsql;

namespace LogWatcher.Storage;

/// <summary>Something that went wrong.</summary>
/// <param name="Id">Counts up, so a later alert has a higher one.</param>
/// <param name="Rule">What was checked.</param>
/// <param name="Message">What was wrong, for people.</param>
/// <param name="StartedAt">When it was noticed.</param>
/// <param name="EndedAt">When it was fine again, or null if it's still going on.</param>
public sealed record Alert(int Id, string Rule, string Message, DateTimeOffset StartedAt, DateTimeOffset? EndedAt);

/// <summary>
/// Keeps the alerts. There's never more than one open alert for each rule.
/// </summary>
public sealed class AlertStore(NpgsqlDataSource dataSource)
{
    private const string Columns = "id, rule, message, started_at, ended_at";

    /// <summary>Starts an alert, unless there already is an open one for this rule.</summary>
    /// <returns>The new alert, or null if there already was one.</returns>
    public async Task<Alert?> StartAsync(
        string rule, string message, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand($"""
            insert into alerts (rule, message, started_at) values ($1, $2, $3)
            on conflict (rule) where ended_at is null do nothing
            returning {Columns}
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = rule });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = message });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = now.UtcDateTime });

        return (await ReadAsync(command, cancellationToken)).SingleOrDefault();
    }

    /// <summary>Ends the open alert for a rule.</summary>
    /// <returns>The alert, or null if there was no open one.</returns>
    public async Task<Alert?> EndAsync(string rule, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            $"update alerts set ended_at = $2 where rule = $1 and ended_at is null returning {Columns}");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = rule });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = now.UtcDateTime });

        return (await ReadAsync(command, cancellationToken)).SingleOrDefault();
    }

    /// <summary>Ends the open alerts of rules that aren't there anymore, because nothing else will.</summary>
    public async Task EndAllExceptAsync(
        IReadOnlyCollection<string> rules, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            "update alerts set ended_at = $2 where rule <> all ($1) and ended_at is null");
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. rules] });
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = now.UtcDateTime });

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Lists the newest alerts, with the ones that are still going on first.</summary>
    public async Task<IReadOnlyList<Alert>> ListAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            $"select {Columns} from alerts order by ended_at is not null, id desc limit $1");
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = limit });

        return await ReadAsync(command, cancellationToken);
    }

    private static async Task<IReadOnlyList<Alert>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var alerts = new List<Alert>();
        while (await reader.ReadAsync(cancellationToken))
        {
            alerts.Add(new Alert(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return alerts;
    }
}
