using System.Diagnostics;
using LogWatcher.Core;
using Npgsql;

namespace LogWatcher.Storage.Tests;

public sealed class LogSearchTests(PostgresFixture postgres)
{
    private static readonly RetentionPolicy Retention = new(DaysToKeep: 2);
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 0, 30, 0, TimeSpan.Zero);

    // Goes over midnight, so it covers two partitions
    private static readonly LogQuery LastHour = new(Now.AddHours(-1), Now);

    private static readonly LogEntry Line = new(
        Timestamp: Now.AddMinutes(-10),
        ReceivedAt: Now,
        Source: "trimmer",
        Host: "laptop",
        Severity: LogSeverity.Information,
        Message: "Started");

    [Fact]
    public async Task Search_ReturnsWholeLinesNewestFirst()
    {
        var older = Line with { Timestamp = Now.AddMinutes(-50) };
        var newer = Line with { Attributes = new Dictionary<string, string> { ["requestId"] = "a1" } };
        await using var database = await CreateDatabaseAsync(older, newer);

        var page = await SearchAsync(database, LastHour);

        Assert.Equal([newer with { Attributes = null }, older], page.Lines.Select(line => line.Entry with { Attributes = null }));
        Assert.Equal(newer.Attributes, page.Lines[0].Entry.Attributes);
        Assert.Null(page.Next);
    }

    [Fact]
    public async Task Search_IncludesTheStartOfTheTimeRangeButNotTheEnd()
    {
        await using var database = await CreateDatabaseAsync(
            Line with { Timestamp = LastHour.From.AddMilliseconds(-1), Message = "Too early" },
            Line with { Timestamp = LastHour.From, Message = "At the start" },
            Line with { Timestamp = LastHour.To, Message = "At the end" });

        Assert.Equal(["At the start"], await FindMessagesAsync(database, LastHour));
    }

    [Fact]
    public async Task Search_CombinesFilters()
    {
        await using var database = await CreateDatabaseAsync(
            Line with { Severity = LogSeverity.Error, Message = "Export failed" },
            Line with { Severity = LogSeverity.Critical, Message = "Export failed badly" },
            Line with { Severity = LogSeverity.Error, Message = "Import failed" },
            Line with { Severity = LogSeverity.Warning, Message = "Export is slow" },
            Line with { Severity = LogSeverity.Error, Message = "Export failed", Source = "portfolio" });

        Assert.Equal(
            ["Export failed badly", "Export failed"],
            await FindMessagesAsync(
                database,
                LastHour with { Source = "trimmer", MinimumSeverity = LogSeverity.Error, Text = "export" }));
    }

    [Theory]
    [InlineData("timeout", "ConnectionTimeoutException: no answer")]
    [InlineData("TIMEOUT", "ConnectionTimeoutException: no answer")]
    [InlineData("100%", "Copied 100% of the files")]
    [InlineData("user_id", "No user_id in the request")]
    [InlineData(@"C:\videos", @"Opened C:\videos\cat.mp4")]
    [InlineData("'; drop table logs; --", "Searched for '; drop table logs; --")]
    [InlineData("café", "Closed the CAFÉ")]
    public async Task Search_FindsTextExactlyAsTyped(string text, string expected)
    {
        await using var database = await CreateDatabaseAsync(
            Line with { Message = "ConnectionTimeoutException: no answer" },
            Line with { Message = "Copied 100% of the files" },
            Line with { Message = "Copied 1000 files" },
            Line with { Message = "No user_id in the request" },
            Line with { Message = "No userSid in the request" },
            Line with { Message = @"Opened C:\videos\cat.mp4" },
            Line with { Message = "Searched for '; drop table logs; --" },
            Line with { Message = "Closed the CAFÉ" });

        Assert.Equal([expected], await FindMessagesAsync(database, LastHour with { Text = text }));
    }

    [Fact]
    public async Task Search_PageByPage_ReturnsEveryLineOnceWhileNewOnesArrive()
    {
        // Lines with the same timestamp end up on different pages
        var lines = Enumerable.Range(0, 250)
            .Select(i => Line with { Timestamp = LastHour.From + TimeSpan.FromMinutes(i / 45 * 10), Message = $"Line {i}" })
            .ToArray();
        await using var database = await CreateDatabaseAsync(lines);

        var found = new List<string>();
        var query = LastHour with { PageSize = 50 };
        do
        {
            var page = await SearchAsync(database, query);
            found.AddRange(page.Lines.Select(line => line.Entry.Message));
            query = query with { Before = page.Next };
            await WriteAsync(database, Line with { Timestamp = Now.AddSeconds(-1), Message = "New" });
        }
        while (query.Before is not null);

        Assert.Equal(lines.Reverse().Select(line => line.Message), found);
    }

    [Fact]
    public async Task Search_FromAPositionAfterTheRange_StaysInTheRange()
    {
        await using var database = await CreateDatabaseAsync(
            Line with { Message = "In the range" },
            Line with { Timestamp = LastHour.To, Message = "After the range" });

        var position = new LogPosition(LastHour.To.AddMinutes(1), Guid.Empty);
        Assert.Equal(["In the range"], await FindMessagesAsync(database, LastHour with { Before = position }));
    }

    [Fact]
    public async Task Search_ForLessThanThreeCharacters_IsRefused()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => SearchAsync(database, LastHour with { Text = "ab" }));
    }

    [Fact]
    public async Task Search_ThatTakesTooLong_IsStopped()
    {
        await using var database = await CreateDatabaseAsync(Line);
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("begin; lock table logs", connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAsync<TimeoutException>(() => new LogSearch(database) { TimeLimit = TimeSpan.FromSeconds(1) }
            .SearchAsync(LastHour, TestContext.Current.CancellationToken));
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(4));

        // Postgres has stopped as well, and isn't still waiting for the table
        command.CommandText = """
            select count(*) from pg_stat_activity
            where datname = current_database() and wait_event_type = 'Lock'
            """;
        Assert.Equal(0L, await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    private static Task<LogPage> SearchAsync(NpgsqlDataSource database, LogQuery query) =>
        new LogSearch(database).SearchAsync(query, TestContext.Current.CancellationToken);

    private static async Task<IEnumerable<string>> FindMessagesAsync(NpgsqlDataSource database, LogQuery query) =>
        (await SearchAsync(database, query)).Lines.Select(line => line.Entry.Message);

    private async Task<NpgsqlDataSource> CreateDatabaseAsync(params LogEntry[] lines)
    {
        var database = await postgres.CreateMigratedDatabaseAsync();
        await new PartitionManager(database).EnsurePartitionsAsync(
            Retention.GetOldestDay(Now), DateOnly.FromDateTime(Now.UtcDateTime), TestContext.Current.CancellationToken);
        await WriteAsync(database, lines);
        return database;
    }

    private static async Task WriteAsync(NpgsqlDataSource database, params LogEntry[] lines) =>
        await new LogWriter(database, Retention).WriteAsync(
            [new LogBatch(Guid.CreateVersion7(), Line.Source, Now, lines)], TestContext.Current.CancellationToken);
}
