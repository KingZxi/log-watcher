using Npgsql;

namespace LogWatcher.Api.Tests;

public sealed class MaintenanceTests(PostgresFixture postgres)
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
    public async Task Startup_ForgetsBatchesThatArePastRetention()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await using (var command = database.CreateCommand("""
            insert into ingested_batches (source, batch_id, received_at) values
                ('expired', uuidv7(), '2026-12-19T23:59:59Z'),
                ('kept', uuidv7(), '2026-12-20T00:00:00Z')
            """))
        {
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using var api = new ApiFactory(database, Now);
        api.StartServer();

        await using var query = database.CreateCommand("select string_agg(source, ',') from ingested_batches");
        Assert.Equal("kept", await query.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    [Fact(Timeout = 30_000)]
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
        while (!api.Logs.Any(record => record.Message.StartsWith("Maintenance failed", StringComparison.Ordinal)))
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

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
