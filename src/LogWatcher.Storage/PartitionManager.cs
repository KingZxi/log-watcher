using System.Globalization;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>
/// Manages the daily partitions of the <c>logs</c> table. Days are always UTC.
/// </summary>
public sealed class PartitionManager(NpgsqlDataSource dataSource)
{
    // Any number works, as long as nothing else in this database uses it
    private const long LockId = 5_164_002;

    /// <summary>
    /// Creates a partition for every day from <paramref name="firstDay"/> to <paramref name="lastDay"/>,
    /// both included. Days that already have one are left alone.
    /// </summary>
    public async Task EnsurePartitionsAsync(
        DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lastDay, firstDay);

        var statements = new List<string>();
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            // DDL can't take parameters, so the dates go straight into the SQL. The explicit +00
            // keeps the boundaries at midnight UTC whatever time zone the connection uses.
            statements.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"""
                create table if not exists {GetPartitionName(day)} partition of logs
                for values from ('{day:yyyy-MM-dd} 00:00:00+00') to ('{day.AddDays(1):yyyy-MM-dd} 00:00:00+00')
                """));
        }

        await ExecuteDdlAsync(statements, cancellationToken);
    }

    /// <summary>
    /// Drops every partition older than <paramref name="oldestDay"/>, with the logs in it.
    /// </summary>
    /// <returns>The days that were dropped, oldest first.</returns>
    public async Task<IReadOnlyList<DateOnly>> DropPartitionsBeforeAsync(
        DateOnly oldestDay, CancellationToken cancellationToken = default)
    {
        var expired = (await GetPartitionDaysAsync(cancellationToken)).Where(day => day < oldestDay).Order().ToList();

        await ExecuteDdlAsync(expired.Select(day => $"drop table if exists {GetPartitionName(day)}"), cancellationToken);
        return expired;
    }

    private async Task<List<DateOnly>> GetPartitionDaysAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            select relname from pg_inherits
            join pg_class on pg_class.oid = inhrelid
            where inhparent = 'logs'::regclass
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var days = new List<DateOnly>();
        while (await reader.ReadAsync(cancellationToken))
        {
            // Any other name isn't one of ours, so leave it alone
            if (DateOnly.TryParseExact(
                reader.GetString(0), "'logs_'yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                days.Add(day);
            }
        }

        return days;
    }

    private async Task ExecuteDdlAsync(IEnumerable<string> statements, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection, transaction);

        // Adding or dropping a partition locks the whole logs table. If a long search is in the way,
        // give up instead of waiting, because new logs would have to queue behind us.
        batch.BatchCommands.Add(new NpgsqlBatchCommand("set local lock_timeout = '3s'"));

        // One copy of the app at a time, because "if not exists" still fails if two create the same table together
        batch.BatchCommands.Add(new NpgsqlBatchCommand($"select pg_advisory_xact_lock({LockId})"));

        foreach (var statement in statements)
        {
            batch.BatchCommands.Add(new NpgsqlBatchCommand(statement));
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static string GetPartitionName(DateOnly day) =>
        string.Create(CultureInfo.InvariantCulture, $"logs_{day:yyyyMMdd}");
}
