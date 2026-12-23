using System.Text;
using System.Text.Json;
using LogWatcher.Core;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>
/// Searches the logs, newest first.
/// </summary>
/// <remarks>
/// A page starts after the last line of the page before it, instead of skipping a number of lines.
/// That way every page is as fast as the first, and new logs coming in don't shift the lines around.
/// </remarks>
public sealed class LogSearch(NpgsqlDataSource dataSource)
{
    /// <summary>How long a search can take. Postgres stops working on it after that.</summary>
    public TimeSpan TimeLimit { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Finds one page of lines.</summary>
    /// <exception cref="ArgumentException">The text is too short to search for.</exception>
    /// <exception cref="TimeoutException">The search took longer than <see cref="TimeLimit"/>.</exception>
    public async Task<LogPage> SearchAsync(LogQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Text is { Length: < LogQuery.MinimumTextLength })
        {
            throw new ArgumentException($"Search for at least {LogQuery.MinimumTextLength} characters.", nameof(query));
        }

        await using var command = CreateCommand(query);
        try
        {
            return await ReadPageAsync(command, query.PageSize, cancellationToken);
        }
        catch (NpgsqlException exception) when (exception.InnerException is TimeoutException)
        {
            throw new TimeoutException("The search took too long.", exception);
        }
    }

    private NpgsqlCommand CreateCommand(LogQuery query)
    {
        var command = dataSource.CreateCommand();
        // Rounded up, because 0 would mean no limit
        command.CommandTimeout = (int)Math.Ceiling(TimeLimit.TotalSeconds);

        // Only the filters that are used go in, so that Postgres can plan for exactly this search
        var sql = new StringBuilder("""
            select id, timestamp, received_at, source, host, severity, message, attributes::text
            from logs
            where timestamp >= $1
            """);
        AddParameter(query.From.UtcDateTime);

        // A position replaces the end of the range. With both, Postgres would start at the end
        // and read all of the earlier pages again to get to the position.
        if (query.Before is { } before && before.Timestamp < query.To)
        {
            var timestamp = AddParameter(before.Timestamp.UtcDateTime);
            sql.Append(" and timestamp <= ").Append(timestamp)
                .Append(" and (timestamp, id) < (").Append(timestamp).Append(", ").Append(AddParameter(before.Id)).Append(')');
        }
        else
        {
            sql.Append(" and timestamp < ").Append(AddParameter(query.To.UtcDateTime));
        }

        if (query.Source is { } source)
        {
            sql.Append(" and source = ").Append(AddParameter(source));
        }

        if (query.MinimumSeverity is { } severity)
        {
            sql.Append(" and severity >= ").Append(AddParameter((short)severity));
        }

        if (query.Text is { } text)
        {
            sql.Append(" and message ilike ").Append(AddParameter($"%{EscapeWildcards(text)}%"));
        }

        // One more than a page, to know whether there is a next one
        sql.Append(" order by timestamp desc, id desc limit ").Append(AddParameter(query.PageSize + 1));

        command.CommandText = sql.ToString();
        return command;

        string AddParameter<T>(T value)
        {
            command.Parameters.Add(new NpgsqlParameter<T> { TypedValue = value });
            return $"${command.Parameters.Count}";
        }
    }

    private static async Task<LogPage> ReadPageAsync(
        NpgsqlCommand command, int pageSize, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var lines = new List<StoredLog>();
        while (await reader.ReadAsync(cancellationToken))
        {
            if (lines.Count == pageSize)
            {
                return new LogPage(lines, new LogPosition(lines[^1].Entry.Timestamp, lines[^1].Id));
            }

            lines.Add(new StoredLog(reader.GetGuid(0), new LogEntry(
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetString(3),
                reader.GetString(4),
                (LogSeverity)reader.GetInt16(5),
                reader.GetString(6),
                reader.IsDBNull(7)
                    ? null
                    : JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(7)))));
        }

        return new LogPage(lines, Next: null);
    }

    // In a like pattern, % matches anything and _ matches any one character
    private static string EscapeWildcards(string text) => text
        .Replace(@"\", @"\\", StringComparison.Ordinal)
        .Replace("%", @"\%", StringComparison.Ordinal)
        .Replace("_", @"\_", StringComparison.Ordinal);
}
