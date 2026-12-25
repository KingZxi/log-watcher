using System.Net.Http.Json;
using LogWatcher.Api.Alerts;
using LogWatcher.Api.Ingest;
using LogWatcher.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace LogWatcher.Api.Tests;

public sealed class AlertTests(PostgresFixture postgres)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero);
    private static readonly QuietOptions Quiet = new() { Source = "shop", Minutes = 5 };
    private static readonly ErrorsOptions Errors = new() { Source = "shop", Count = 3, Minutes = 5 };

    [Fact]
    public async Task AppGoesQuiet_StartsOneAlert_AndEndsItWhenTheAppIsBack()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, Now, settings: new Dictionary<string, string>
        {
            ["Alerts:Quiet:0:Source"] = "shop",
            ["Alerts:Quiet:0:Minutes"] = "5",
        });
        using var client = await api.CreateClientForAsync("shop");
        await SendAsync(client);

        api.Clock.Advance(TimeSpan.FromMinutes(5));
        var alert = await WaitForAlertAsync(database, alert => alert.EndedAt is null);

        Assert.Equal("shop hasn't logged anything for 5 min. The last line is from 2026-12-24 09:30:00 UTC.", alert.Message);

        await SendAsync(client);
        api.Clock.Advance(TimeSpan.FromSeconds(15));
        var ended = await WaitForAlertAsync(database, alert => alert.EndedAt is not null);

        Assert.Equal(alert with { EndedAt = ended.EndedAt }, ended);
        Assert.Contains(api.Logs, record => record.Message == $"Alert: {alert.Message}");
    }

    [Theory]
    [InlineData(4, 60, CheckStatus.Fine)]
    [InlineData(4, 1, CheckStatus.Fine)]
    [InlineData(5, 60, CheckStatus.Wrong)]
    [InlineData(5, 4, CheckStatus.NotSure)] // the API only just started, so maybe there are lines on their way
    public async Task Quiet_DependsOnTheLastLine_AndOnHowLongTheApiIsRunning(
        int lastLine, int started, CheckStatus expected)
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await InsertAsync(database, "shop", severity: 3, Now.AddMinutes(-lastLine));
        // From another app, and with a clock that's wrong
        await InsertAsync(database, "blog", severity: 3, Now);
        await InsertAsync(database, "shop", severity: 3, Now.AddMinutes(30));
        var rule = new QuietRule(Quiet, new LogActivity(database), Now.AddMinutes(-started));

        Assert.Equal(expected, (await rule.CheckAsync(Now, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Quiet_WithoutAnyLines_IsNotSure()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var rule = new QuietRule(Quiet, new LogActivity(database), Now.AddDays(-1));

        Assert.Equal(
            new CheckResult(CheckStatus.NotSure), await rule.CheckAsync(Now, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Errors_CountsOnlyRecentErrorsOfTheApp()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        var rule = new ErrorsRule(Errors, new LogActivity(database));
        await InsertAsync(database, "shop", severity: 5, Now);
        await InsertAsync(database, "shop", severity: 6, Now.AddMinutes(-4));
        await InsertAsync(database, "shop", severity: 5, Now.AddMinutes(-5));
        await InsertAsync(database, "shop", severity: 4, Now);
        await InsertAsync(database, "blog", severity: 5, Now);

        Assert.Equal(
            new CheckResult(CheckStatus.Fine), await rule.CheckAsync(Now, TestContext.Current.CancellationToken));

        await InsertAsync(database, "shop", severity: 5, Now);

        Assert.Equal(
            new CheckResult(CheckStatus.Wrong, "shop logged 3 errors in 5 min."),
            await rule.CheckAsync(Now, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Quiet:0:Source", "shop", "Minutes has to be more than 0")]
    [InlineData("Quiet:0:Minutes", "5", "\"\" isn't the name of an app")]
    [InlineData("Errors:0:Source", "shop", "Minutes and Count have to be more than 0")]
    [InlineData("Quite:0:Source", "shop", "'Quite'")]
    public void Settings_WithAMistake_AreRefused(string name, string value, string mistake)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new($"Alerts:{name}", value)])
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(() => AlertOptions.Read(configuration));

        Assert.Contains(mistake, exception.Message, StringComparison.Ordinal);
    }

    private static async Task SendAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/ingest", UriKind.Relative),
            new IngestRequest("laptop", [new IngestLine("hello")]),
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private static async Task InsertAsync(
        NpgsqlDataSource database, string source, short severity, DateTimeOffset timestamp)
    {
        var day = DateOnly.FromDateTime(timestamp.UtcDateTime);
        await new PartitionManager(database).EnsurePartitionsAsync(day, day, TestContext.Current.CancellationToken);
        await using var command = database.CreateCommand(
            "insert into logs (timestamp, severity, source, host, message) values ($1, $2, $3, 'laptop', 'hello')");
        command.Parameters.Add(new NpgsqlParameter<DateTime> { TypedValue = timestamp.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = severity });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = source });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<Alert> WaitForAlertAsync(NpgsqlDataSource database, Func<Alert, bool> isExpected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        IReadOnlyList<Alert> alerts;
        do
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            alerts = await new AlertStore(database).ListAsync(10, TestContext.Current.CancellationToken);
        }
        while (!alerts.Any(isExpected) && DateTime.UtcNow < deadline);

        var alert = Assert.Single(alerts);
        Assert.True(isExpected(alert));
        return alert;
    }
}
