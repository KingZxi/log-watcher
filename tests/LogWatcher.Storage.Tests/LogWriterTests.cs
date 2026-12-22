using System.Globalization;
using System.Text.Json;
using LogWatcher.Core;
using Npgsql;

namespace LogWatcher.Storage.Tests;

public sealed class LogWriterTests(PostgresFixture postgres)
{
    private static readonly RetentionPolicy Retention = new(DaysToKeep: 2);
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);

    private static readonly LogEntry Line = new(
        Timestamp: Now.AddSeconds(-5),
        ReceivedAt: Now,
        Source: "trimmer",
        Host: "laptop",
        Severity: LogSeverity.Information,
        Message: "Started");

    [Fact]
    public async Task Write_KeepsEveryField()
    {
        await using var database = await CreateDatabaseAsync();
        var entry = new LogEntry(
            Timestamp: new DateTimeOffset(2026, 12, 21, 23, 15, 0, 123, TimeSpan.FromHours(5.5)),
            ReceivedAt: Now,
            Source: "trimmer",
            Host: "laptop",
            Severity: LogSeverity.Error,
            Message: "Couldn't open \"café.mp4\" 🎬\n\tat Trimmer.Open()",
            Attributes: new Dictionary<string, string> { ["requestId"] = "a1", ["path"] = "C:\\videos" });

        await new LogWriter(database, Retention).WriteAsync([NewBatch(entry)], TestContext.Current.CancellationToken);

        var stored = Assert.Single(await ReadAllAsync(database));
        Assert.Equal(entry with { Attributes = null }, stored with { Attributes = null });
        Assert.Equal(entry.Attributes, stored.Attributes);
    }

    [Fact]
    public async Task Write_100000Lines_ReadsThemAllBackInOrder()
    {
        await using var database = await CreateDatabaseAsync();
        var start = Now.AddHours(-5);
        // Ten lines share each timestamp, to check that lines with the same time keep their order
        var entries = Enumerable.Range(0, 100_000)
            .Select(i => Line with { Timestamp = start + TimeSpan.FromSeconds(i / 10), Message = $"Line {i}" })
            .ToArray();

        await new LogWriter(database, Retention).WriteAsync([NewBatch(entries)], TestContext.Current.CancellationToken);

        Assert.Equal(entries, await ReadAllAsync(database));
    }

    [Theory]
    [InlineData("1970-01-01T00:00:00+00:00")]
    [InlineData("2026-12-19T23:59:59+00:00")]
    [InlineData("2099-01-01T00:00:00+00:00")]
    public async Task Write_TimestampOutsideTheKeptDays_StoresTheLineUnderTheTimeItArrived(string timestamp)
    {
        await using var database = await CreateDatabaseAsync();
        var bad = Line with
        {
            Timestamp = DateTimeOffset.Parse(timestamp, CultureInfo.InvariantCulture),
            Attributes = new Dictionary<string, string> { ["requestId"] = "a1" },
        };

        await new LogWriter(database, Retention).WriteAsync([NewBatch(Line, bad, Line)], TestContext.Current.CancellationToken);

        var stored = await ReadAllAsync(database);
        Assert.Equal(3, stored.Count);
        var moved = Assert.Single(stored, entry => entry.Attributes is not null);
        Assert.Equal(Now, moved.Timestamp);
        Assert.Equal("a1", moved.Attributes!["requestId"]);
        Assert.StartsWith(
            timestamp[..19], moved.Attributes[LogWriter.OriginalTimestampAttribute], StringComparison.Ordinal);
    }

    [Fact]
    public Task Write_TextWithNul_IsStoredWithoutIt() =>
        AssertStoredAsAsync("before\0after", "beforeafter");

    // Not a [Theory], because half an emoji doesn't survive being written in an attribute
    [Fact]
    public Task Write_TextWithHalfAnEmoji_IsStoredWithAReplacementCharacter() =>
        AssertStoredAsAsync("cut off \uD83C", "cut off \uFFFD");

    [Fact]
    public async Task Write_BatchThatIsAlreadySaved_IsSkipped()
    {
        await using var database = await CreateDatabaseAsync();
        var writer = new LogWriter(database, Retention);
        var batch = NewBatch(Line, Line);
        var other = NewBatch(Line);
        await writer.WriteAsync([batch], TestContext.Current.CancellationToken);

        // Once more on its own, then twice next to a new one
        Assert.Equal([0], await writer.WriteAsync([batch], TestContext.Current.CancellationToken));
        Assert.Equal([0, 1, 0], await writer.WriteAsync([batch, other, other], TestContext.Current.CancellationToken));

        Assert.Equal(3, (await ReadAllAsync(database)).Count);
    }

    [Fact]
    public async Task Write_SameBatchFromSeveralCopiesOfTheApp_IsSavedOnce()
    {
        await using var database = await CreateDatabaseAsync();
        var batch = NewBatch([.. Enumerable.Repeat(Line, 1_000)]);

        var saved = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => new LogWriter(database, Retention)
            .WriteAsync([batch], TestContext.Current.CancellationToken)));

        Assert.Equal(1_000, saved.Sum(lines => Assert.Single(lines)));
        Assert.Equal(1_000, (await ReadAllAsync(database)).Count);
    }

    [Fact]
    public async Task Write_SameIdFromAnotherSource_IsADifferentBatch()
    {
        await using var database = await CreateDatabaseAsync();
        var batch = NewBatch(Line);
        var other = batch with { Source = "portfolio", Entries = [Line with { Source = "portfolio" }] };

        Assert.Equal(
            [1, 1],
            await new LogWriter(database, Retention).WriteAsync([batch, other], TestContext.Current.CancellationToken));
    }

    private async Task AssertStoredAsAsync(string text, string expected)
    {
        await using var database = await CreateDatabaseAsync();
        var bad = Line with
        {
            Source = text,
            Host = text,
            Message = text,
            Attributes = new Dictionary<string, string> { [text] = text },
        };

        await new LogWriter(database, Retention).WriteAsync([NewBatch(Line, bad, Line)], TestContext.Current.CancellationToken);

        var stored = await ReadAllAsync(database);
        Assert.Equal(3, stored.Count);
        var cleaned = Assert.Single(stored, entry => entry.Attributes is not null);
        Assert.Equal((expected, expected, expected), (cleaned.Source, cleaned.Host, cleaned.Message));
        Assert.Equal(expected, cleaned.Attributes![expected]);
    }

    private static LogBatch NewBatch(params LogEntry[] entries) =>
        new(Guid.CreateVersion7(), Line.Source, Now, entries);

    private async Task<NpgsqlDataSource> CreateDatabaseAsync()
    {
        var database = await postgres.CreateMigratedDatabaseAsync();
        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        await new PartitionManager(database).EnsurePartitionsAsync(
            Retention.GetOldestDay(Now), today.AddDays(1), TestContext.Current.CancellationToken);
        return database;
    }

    private static async Task<List<LogEntry>> ReadAllAsync(NpgsqlDataSource database)
    {
        await using var command = database.CreateCommand("""
            select timestamp, received_at, source, host, severity, message, attributes::text
            from logs
            order by timestamp, id
            """);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var entries = new List<LogEntry>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            entries.Add(new LogEntry(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetString(2),
                reader.GetString(3),
                (LogSeverity)reader.GetInt16(4),
                reader.GetString(5),
                reader.IsDBNull(6)
                    ? null
                    : JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(6))));
        }

        return entries;
    }
}
