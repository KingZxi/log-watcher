using Npgsql;

namespace LogWatcher.Storage.Tests;

public sealed class PartitionManagerTests(PostgresFixture postgres)
{
    private static readonly DateOnly Dec30 = new(2026, 12, 30);
    private static readonly DateOnly Jan2 = new(2027, 1, 2);

    [Fact]
    public async Task EnsurePartitions_CreatesOnePartitionPerDay()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();

        await new PartitionManager(database).EnsurePartitionsAsync(
            Dec30, Jan2, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["logs_20261230", "logs_20261231", "logs_20270101", "logs_20270102"],
            await GetPartitionsAsync(database));
    }

    [Fact]
    public async Task EnsurePartitions_WhenSomeExist_AddsOnlyTheMissingDays()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var partitions = new PartitionManager(database);
        await partitions.EnsurePartitionsAsync(Dec30, Dec30, TestContext.Current.CancellationToken);
        await InsertAsync(database, "2026-12-30T12:00:00Z");

        await partitions.EnsurePartitionsAsync(
            Dec30, Dec30.AddDays(1), TestContext.Current.CancellationToken);

        Assert.Equal(["logs_20261230", "logs_20261231"], await GetPartitionsAsync(database));
        Assert.Equal("logs_20261230", await GetPartitionOfOnlyRowAsync(database));
    }

    [Fact]
    public async Task EnsurePartitions_WhenSeveralCopiesStartTogether_AllSucceed()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => new PartitionManager(database).EnsurePartitionsAsync(
            Dec30, Jan2, TestContext.Current.CancellationToken)));

        Assert.Equal(4, (await GetPartitionsAsync(database)).Count);
    }

    [Theory]
    [InlineData("2026-12-30T00:00:00Z", "logs_20261230")]
    [InlineData("2026-12-30T23:59:59.999999Z", "logs_20261230")]
    [InlineData("2026-12-31T00:00:00Z", "logs_20261231")]
    public async Task Partitions_SplitAtMidnightUtc_WhateverTheConnectionTimeZone(
        string timestamp, string expectedPartition)
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync(timeZone: "Pacific/Auckland");
        await new PartitionManager(database).EnsurePartitionsAsync(
            Dec30, Jan2, TestContext.Current.CancellationToken);

        await InsertAsync(database, timestamp);

        Assert.Equal(expectedPartition, await GetPartitionOfOnlyRowAsync(database));
    }

    [Fact]
    public async Task DropPartitionsBefore_DropsOnlyOlderDays()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var partitions = new PartitionManager(database);
        await partitions.EnsurePartitionsAsync(Dec30, Jan2, TestContext.Current.CancellationToken);
        await InsertAsync(database, "2026-12-31T23:59:59Z");
        await InsertAsync(database, "2027-01-01T00:00:00Z");

        var dropped = await partitions.DropPartitionsBeforeAsync(
            new DateOnly(2027, 1, 1), TestContext.Current.CancellationToken);

        Assert.Equal([Dec30, Dec30.AddDays(1)], dropped);
        Assert.Equal(["logs_20270101", "logs_20270102"], await GetPartitionsAsync(database));
        Assert.Equal("logs_20270101", await GetPartitionOfOnlyRowAsync(database));
    }

    [Fact]
    public async Task DropPartitionsBefore_WhileASearchIsRunning_GivesUpInsteadOfBlockingNewLogs()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var partitions = new PartitionManager(database);
        await partitions.EnsurePartitionsAsync(Dec30, Jan2, TestContext.Current.CancellationToken);

        // An open transaction that has read the table holds the same lock as a long search
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var search = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("select count(*) from logs", connection, search);
        await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => partitions.DropPartitionsBeforeAsync(Jan2, TestContext.Current.CancellationToken));

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, exception.SqlState);
        Assert.Equal(4, (await GetPartitionsAsync(database)).Count);
    }

    [Fact]
    public async Task TimeRangeQuery_ReadsOnlyTheMatchingPartitions()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await new PartitionManager(database).EnsurePartitionsAsync(
            Dec30, Jan2, TestContext.Current.CancellationToken);

        var plan = string.Join('\n', await ReadStringsAsync(database, """
            explain select * from logs
            where timestamp >= '2026-12-31T06:00:00Z' and timestamp < '2027-01-01T06:00:00Z'
            """));

        Assert.Contains("logs_20261231", plan, StringComparison.Ordinal);
        Assert.Contains("logs_20270101", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("logs_20261230", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("logs_20270102", plan, StringComparison.Ordinal);
    }

    private static async Task InsertAsync(NpgsqlDataSource database, string timestamp)
    {
        await using var command = database.CreateCommand("""
            insert into logs (timestamp, severity, source, host, message)
            values ($1::timestamptz, 3, 'api', 'laptop', 'hello')
            """);
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = timestamp });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<string> GetPartitionOfOnlyRowAsync(NpgsqlDataSource database) =>
        Assert.Single(await ReadStringsAsync(database, "select tableoid::regclass::text from logs"));

    private static Task<List<string>> GetPartitionsAsync(NpgsqlDataSource database) =>
        ReadStringsAsync(database, """
            select inhrelid::regclass::text from pg_inherits
            where inhparent = 'logs'::regclass
            order by 1
            """);

    private static async Task<List<string>> ReadStringsAsync(NpgsqlDataSource database, string sql)
    {
        await using var command = database.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var values = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
