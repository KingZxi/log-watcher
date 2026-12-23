using LogGen;
using LogWatcher.Core;
using LogWatcher.Storage;

namespace LogWatcher.Api.Tests;

public sealed class LogGenTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Send_FillsTheTimeRangeWithLinesOfEveryLevel()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now);
        using var client = await api.CreateClientForAsync("shop");
        var lines = new LineGenerator(new Random(1)).Generate(20_000, from: Now.AddHours(-24), to: Now);

        await new LogSender(client, TextWriter.Null).SendAsync(lines, TestContext.Current.CancellationToken);

        var saved = (await new LogSearch(database).SearchAsync(
            new LogQuery(Now.AddHours(-24), Now) { PageSize = 30_000 }, TestContext.Current.CancellationToken)).Lines;
        Assert.Equal(20_000, saved.Count);
        Assert.Equal(Now.AddHours(-24), saved[^1].Entry.Timestamp);
        Assert.Equal(
            [LogSeverity.Debug, LogSeverity.Information, LogSeverity.Warning, LogSeverity.Error, LogSeverity.Critical],
            saved.Select(line => line.Entry.Severity).Distinct().Order());
    }
}
