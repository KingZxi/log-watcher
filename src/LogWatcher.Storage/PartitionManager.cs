using System.Globalization;
using Npgsql;

namespace LogWatcher.Storage;

/// <summary>
/// Manages the daily partitions of the <c>logs</c> table. Days are always UTC.
/// </summary>
public sealed class PartitionManager(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Creates a partition for every day from <paramref name="firstDay"/> to <paramref name="lastDay"/>,
    /// both included. Days that already have one are left alone.
    /// </summary>
    public async Task EnsurePartitionsAsync(
        DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lastDay, firstDay);

        await using var batch = dataSource.CreateBatch();
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            batch.BatchCommands.Add(new NpgsqlBatchCommand(CreatePartitionSql(day)));
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    // DDL can't take parameters, so the dates go straight into the SQL. The explicit +00
    // keeps the boundaries at midnight UTC whatever time zone the connection uses.
    private static string CreatePartitionSql(DateOnly day) => string.Create(
        CultureInfo.InvariantCulture,
        $"""
        create table if not exists logs_{day:yyyyMMdd} partition of logs
        for values from ('{day:yyyy-MM-dd} 00:00:00+00') to ('{day.AddDays(1):yyyy-MM-dd} 00:00:00+00')
        """);
}
