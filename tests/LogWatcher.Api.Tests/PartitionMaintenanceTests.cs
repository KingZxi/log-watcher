using Npgsql;

namespace LogWatcher.Api.Tests;

public sealed class PartitionMaintenanceTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Startup_OnEmptyDatabase_CreatesPartitionsForTheKeptDaysAndTheNextWeek()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);

        api.StartServer();

        // Two days kept, today, and seven days ahead
        Assert.Equal(("logs_20261220", "logs_20261229", 10), await GetPartitionsAsync(database));
    }

    [Fact]
    public async Task EveryHour_AddsNewDaysAndDropsOldOnes()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        api.StartServer();

        api.Clock.Advance(TimeSpan.FromDays(1));

        await WaitForPartitionsAsync(database, ("logs_20261221", "logs_20261230", 10));
    }

    [Fact]
    public async Task EveryHour_WhenARunFails_TriesAgainTheNextHour()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        api.StartServer();

        await using (var command = database.CreateCommand("alter table logs rename to hidden"))
        {
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        api.Clock.Advance(TimeSpan.FromDays(1));
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        await using (var command = database.CreateCommand("alter table hidden rename to logs"))
        {
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        api.Clock.Advance(TimeSpan.FromHours(1));

        await WaitForPartitionsAsync(database, ("logs_20261221", "logs_20261230", 10));
    }

    private static async Task WaitForPartitionsAsync(
        NpgsqlDataSource database, (string First, string Last, long Count) expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await GetPartitionsAsync(database) != expected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(expected, await GetPartitionsAsync(database));
    }

    private static async Task<(string First, string Last, long Count)> GetPartitionsAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("""
            select min(relname::text), max(relname::text), count(*) from pg_inherits
            join pg_class on pg_class.oid = inhrelid
            where inhparent = 'logs'::regclass
            """);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        await reader.ReadAsync(TestContext.Current.CancellationToken);
        return (reader.GetString(0), reader.GetString(1), reader.GetInt64(2));
    }
}
