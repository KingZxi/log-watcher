using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LogWatcher.Api.Ingest;
using LogWatcher.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LogWatcher.Api.Tests;

public sealed partial class LogFilesTests(PostgresFixture postgres) : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("logwatcher-");

    [Fact]
    public void AddLogFiles_WritesJsonLinesThatTheAgentUnderstands()
    {
        LogOrder(_directory.FullName);

        var file = Assert.Single(_directory.GetFiles());
        Assert.Matches(@"^shop-\d{8}\.log$", file.Name);
        var line = JsonDocument.Parse(Assert.Single(File.ReadAllLines(file.FullName))).RootElement;
        Assert.True(line.GetProperty("@t").TryGetDateTimeOffset(out _));
        Assert.Equal("Warning", line.GetProperty("@l").GetString());
        Assert.Equal("Order {Id} is late", line.GetProperty("@mt").GetString());
        Assert.Equal(7, line.GetProperty("Id").GetInt32());
        Assert.Equal("shop", line.GetProperty("App").GetString());
    }

    [Fact]
    public void AddLogFiles_WithoutADirectory_WritesNothing()
    {
        LogOrder(directory: null);

        Assert.Empty(_directory.GetFiles());
    }

    // The API's own logs come back to it through the agent. A line about every batch would go round forever.
    [Fact]
    public async Task Api_WhenItReceivesLogs_WritesNothingAboutIt()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow, logDirectory: _directory.FullName);
        // The in-memory test server warns about its missing size limits, so use the real one
        api.UseKestrel(0);
        using var client = await api.CreateClientForAsync("log-watcher");
        var before = ReadLogs();
        Assert.Contains(before, line => line.Contains("Application started", StringComparison.Ordinal));

        using var response = await client.PostAsJsonAsync(
            new Uri("/api/ingest", UriKind.Relative),
            new IngestRequest("laptop", [new IngestLine("hello")]),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(before, ReadLogs());
    }

    public void Dispose() => _directory.Delete(recursive: true);

    // The file is still open for writing
    private List<string> ReadLogs()
    {
        using var stream = Assert.Single(_directory.GetFiles())
            .Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return [.. reader.ReadToEnd().Split('\n')];
    }

    private static void LogOrder(string? directory)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration["LogDirectory"] = directory;
        builder.AddLogFiles("shop");
        using var host = builder.Build();
        LogLateOrder(host.Services.GetService(typeof(ILogger<LogFilesTests>)) as ILogger
            ?? throw new InvalidOperationException("There's no logger."), 7);
    }

    [LoggerMessage(LogLevel.Warning, "Order {Id} is late")]
    private static partial void LogLateOrder(ILogger logger, int id);
}
