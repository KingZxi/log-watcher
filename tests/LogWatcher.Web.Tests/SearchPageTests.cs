using System.Net;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using LogWatcher.Core;
using LogWatcher.Storage;
using Npgsql;

namespace LogWatcher.Web.Tests;

public sealed class SearchPageTests(PostgresFixture postgres)
{
    private static readonly RetentionPolicy Retention = new(DaysToKeep: 2);
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private static readonly LogEntry Line = new(
        Timestamp: Now.AddMinutes(-10),
        ReceivedAt: Now,
        Source: "trimmer",
        Host: "laptop",
        Severity: LogSeverity.Information,
        Message: "Started");

    [Fact]
    public async Task Filters_AreUsedAndStayFilledIn()
    {
        await using var database = await CreateDatabaseAsync(
            Line with { Severity = LogSeverity.Error, Message = "Export failed" },
            Line with { Severity = LogSeverity.Error, Message = "Import failed" },
            Line with { Severity = LogSeverity.Information, Message = "Export finished" },
            Line with { Severity = LogSeverity.Error, Message = "Export failed too", Source = "portfolio" },
            Line with { Severity = LogSeverity.Error, Message = "Export failed earlier", Timestamp = Now.AddHours(-2) });
        await using var app = new WebFactory(database.ConnectionString, Now);

        var page = await GetPageAsync(app, "/?text=export&source=trimmer&level=Error&range=1h");

        Assert.Equal(["Export failed"], GetMessages(page));
        Assert.Equal("export", page.QuerySelector<IHtmlInputElement>("[name=text]")!.Value);
        Assert.Equal(
            ["trimmer", "Error", "1h"],
            page.QuerySelectorAll<IHtmlSelectElement>("select").Select(select => select.Value));
    }

    [Fact]
    public async Task OlderLink_LeadsThroughAllLinesAndKeepsTheFilters()
    {
        var lines = Enumerable.Range(0, 250)
            .Select(i => Line with { Timestamp = Now.AddMinutes(-i), Message = $"Line {i}" })
            .ToArray();
        await using var database = await CreateDatabaseAsync(
            [.. lines, Line with { Message = "Line of another app", Source = "portfolio" }]);
        await using var app = new WebFactory(database.ConnectionString, Now);

        var found = new List<string>();
        var pages = 0;
        var address = "/?source=trimmer&text=line";
        while (address is not null)
        {
            var page = await GetPageAsync(app, address);
            found.AddRange(GetMessages(page));
            pages++;

            // There's only a way back when there's something to go back to
            Assert.Equal(pages > 1, page.QuerySelectorAll("nav a").Any(link => link.TextContent == "Newest"));
            address = page.QuerySelector("a[rel=next]")?.GetAttribute("href");
        }

        // Line 0 was written right now, and the time range goes up to now
        Assert.Equal(lines.Skip(1).Select(line => line.Message), found);
        Assert.Equal(3, pages);
    }

    [Theory]
    [InlineData("/?text=zebra", "No lines found")]
    [InlineData("/?before=2026-12-20T00:00:00.0000000Z_01981000-0000-7000-8000-000000000000", "no older lines")]
    public async Task NothingFound_SaysWhatToDo(string address, string expected)
    {
        await using var database = await CreateDatabaseAsync(Line);
        await using var app = new WebFactory(database.ConnectionString, Now);

        var page = await GetPageAsync(app, address);

        Assert.Contains(expected, page.QuerySelector(".empty")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NewInstallation_SaysHowToStart()
    {
        await using var database = await postgres.CreateMigratedDatabaseAsync();
        await using var app = new WebFactory(database.ConnectionString, Now);

        var page = await GetPageAsync(app, "/");

        Assert.Contains("no apps yet", page.QuerySelector(".empty")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShortText_IsExplained()
    {
        await using var database = await CreateDatabaseAsync(Line);
        await using var app = new WebFactory(database.ConnectionString, Now);

        var page = await GetPageAsync(app, "/?text=ab");

        Assert.Equal("Type at least 3 characters to search for.", GetProblem(page));
        Assert.Equal("ab", page.QuerySelector<IHtmlInputElement>("[name=text]")!.Value);
    }

    [Fact]
    public async Task SlowSearch_IsStoppedAndExplained()
    {
        await using var database = await CreateDatabaseAsync(Line);
        await using var app = new WebFactory(database.ConnectionString, Now);
        await using var connection = await database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("begin; lock table logs", connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var page = await GetPageAsync(app, "/");

        Assert.Contains("so it was stopped", GetProblem(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DatabaseOutage_IsExplained()
    {
        // Nothing listens on this port
        await using var app = new WebFactory("Host=127.0.0.1;Port=1", Now);

        var page = await GetPageAsync(app, "/");

        Assert.Contains("database can't be reached", GetProblem(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Page_DoesNotAllowScripts()
    {
        await using var database = await CreateDatabaseAsync(Line);
        await using var app = new WebFactory(database.ConnectionString, Now);
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.StartsWith("default-src 'none';", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src", policy, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OtherHostName_IsRefused()
    {
        // A website can point its own name at 127.0.0.1 to read what runs there. The name gives it away.
        await using var app = new WebFactory("Host=127.0.0.1;Port=1", Now);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Host = "evil.example";

        using var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownAddress_IsNotFound()
    {
        await using var app = new WebFactory("Host=127.0.0.1;Port=1", Now);
        using var client = app.CreateClient();

        using var response = await client.GetAsync("/nothing-here", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(
            "There's no page here",
            WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)),
            StringComparison.Ordinal);
    }

    private static async Task<IHtmlDocument> GetPageAsync(WebFactory app, string address)
    {
        using var client = app.CreateClient();
        return new HtmlParser().ParseDocument(
            await client.GetStringAsync(address, TestContext.Current.CancellationToken));
    }

    private static IEnumerable<string> GetMessages(IHtmlDocument page) =>
        page.QuerySelectorAll("summary").Select(summary => summary.TextContent.Trim());

    private static string GetProblem(IHtmlDocument page) => page.QuerySelector("[role=alert]")!.TextContent;

    private async Task<NpgsqlDataSource> CreateDatabaseAsync(params LogEntry[] lines)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var database = await postgres.CreateMigratedDatabaseAsync();
        await new PartitionManager(database).EnsurePartitionsAsync(
            Retention.GetOldestDay(Now), DateOnly.FromDateTime(Now.UtcDateTime), cancellationToken);

        foreach (var app in lines.GroupBy(line => line.Source))
        {
            await new ApiKeyStore(database).CreateAsync(app.Key, cancellationToken);
            await new LogWriter(database, Retention).WriteAsync(
                [new LogBatch(Guid.CreateVersion7(), app.Key, Now, [.. app])], cancellationToken);
        }

        return database;
    }
}
