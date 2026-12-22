using System.Globalization;
using System.Text;
using System.Text.Json;
using LogWatcher.Core;
using Npgsql;
using NpgsqlTypes;

namespace LogWatcher.Storage;

/// <summary>
/// Writes log lines to Postgres in bulk with binary <c>COPY</c>.
/// </summary>
/// <remarks>
/// <c>COPY</c> saves all of the lines or none of them. Anything in a line that Postgres would refuse
/// is fixed first, so that one bad line can't lose the good ones around it.
/// </remarks>
public sealed class LogWriter(NpgsqlDataSource dataSource, RetentionPolicy retention)
{
    /// <summary>The attribute that keeps a line's own timestamp when it can't be stored under it.</summary>
    public const string OriginalTimestampAttribute = "original_timestamp";

    private const string CopySql = """
        copy logs (timestamp, received_at, severity, source, host, message, attributes)
        from stdin (format binary)
        """;

    public async Task WriteAsync(IEnumerable<LogEntry> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var copy = await connection.BeginBinaryImportAsync(CopySql, cancellationToken);

        foreach (var entry in entries)
        {
            var (timestamp, attributes) = ChooseTimestamp(entry);

            await copy.StartRowAsync(cancellationToken);
            await copy.WriteAsync(timestamp.UtcDateTime, NpgsqlDbType.TimestampTz, cancellationToken);
            await copy.WriteAsync(entry.ReceivedAt.UtcDateTime, NpgsqlDbType.TimestampTz, cancellationToken);
            await copy.WriteAsync((short)entry.Severity, NpgsqlDbType.Smallint, cancellationToken);
            await copy.WriteAsync(Clean(entry.Source), NpgsqlDbType.Text, cancellationToken);
            await copy.WriteAsync(Clean(entry.Host), NpgsqlDbType.Text, cancellationToken);
            await copy.WriteAsync(Clean(entry.Message), NpgsqlDbType.Text, cancellationToken);

            if (attributes is null)
            {
                await copy.WriteNullAsync(cancellationToken);
            }
            else
            {
                await copy.WriteAsync(ToJson(attributes), NpgsqlDbType.Jsonb, cancellationToken);
            }
        }

        // Without this, disposing the importer cancels the copy and nothing is saved
        await copy.CompleteAsync(cancellationToken);
    }

    // A timestamp outside the kept days has no partition, so the line goes under the time it arrived
    private (DateTimeOffset Timestamp, IReadOnlyDictionary<string, string>? Attributes) ChooseTimestamp(LogEntry entry)
    {
        if (retention.Covers(entry.Timestamp, entry.ReceivedAt))
        {
            return (entry.Timestamp, entry.Attributes);
        }

        var attributes = new Dictionary<string, string>(entry.Attributes ?? new Dictionary<string, string>())
        {
            [OriginalTimestampAttribute] = entry.Timestamp.ToString("O", CultureInfo.InvariantCulture),
        };
        return (entry.ReceivedAt, attributes);
    }

    private static string ToJson(IReadOnlyDictionary<string, string> attributes)
    {
        var cleaned = new Dictionary<string, string>(attributes.Count);
        foreach (var (key, value) in attributes)
        {
            cleaned[Clean(key)] = Clean(value);
        }

        return JsonSerializer.Serialize(cleaned);
    }

    private static string Clean(string value)
    {
        // Postgres can't store NUL in text or jsonb
        value = value.Replace("\0", "", StringComparison.Ordinal);

        // Half an emoji (a surrogate without its pair) isn't valid UTF-8. Encoding replaces it with U+FFFD.
        return value.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF')
            ? Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(value))
            : value;
    }
}
