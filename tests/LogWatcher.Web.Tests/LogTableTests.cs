using Bunit;
using LogWatcher.Core;
using LogWatcher.Storage;
using LogWatcher.Web.Components;

namespace LogWatcher.Web.Tests;

public sealed class LogTableTests : BunitContext
{
    private static readonly LogEntry Line = new(
        Timestamp: new DateTimeOffset(2026, 7, 15, 12, 0, 0, 250, TimeSpan.Zero),
        ReceivedAt: new DateTimeOffset(2026, 7, 15, 12, 0, 1, TimeSpan.Zero),
        Source: "trimmer",
        Host: "laptop",
        Severity: LogSeverity.Error,
        Message: "Export failed");

    [Fact]
    public void Line_IsShownWithItsDetails()
    {
        var table = Render(Line with { Attributes = new Dictionary<string, string> { ["requestId"] = "a1" } });

        // London is an hour ahead of UTC in summer
        Assert.Equal(
            ["2026-07-15 13:00:00.250", "Error", "trimmer"],
            table.FindAll("td").Take(3).Select(cell => cell.TextContent));
        Assert.Equal("Export failed", table.Find("summary").TextContent.Trim());
        Assert.Equal(["Host", "Received", "requestId"], table.FindAll("dt").Select(name => name.TextContent));
        Assert.Equal(["laptop", "2026-07-15 13:00:01.000", "a1"], table.FindAll("dd").Select(value => value.TextContent));
        Assert.Empty(table.FindAll("pre"));
    }

    [Fact]
    public void LineWithAnException_ShowsItsNameAndKeepsTheRestTogether()
    {
        var table = Render(Line with { Message = "Export failed\nSystem.IO.IOException: Disk full\n   at Exporter.Run()" });

        Assert.Equal("System.IO.IOException: Disk full", table.Find("summary .preview").TextContent);
        Assert.Equal("System.IO.IOException: Disk full\n   at Exporter.Run()", table.Find("pre").TextContent);
    }

    [Fact]
    public void Html_IsShownAsTextAndNeverRuns()
    {
        const string Html = "<script>alert(1)</script><img src=x onerror=alert(1)>";
        var table = Render(Line with
        {
            Source = Html,
            Host = Html,
            Message = $"{Html}\n{Html}",
            Attributes = new Dictionary<string, string> { [Html] = Html },
        });

        Assert.Empty(table.FindAll("script, img"));
        Assert.Equal(Html, table.Find("pre").TextContent);
        Assert.Equal(Html, table.FindAll("dt")[^1].TextContent);
        Assert.Equal(Html, table.FindAll("dd")[^1].TextContent);
    }

    private IRenderedComponent<LogTable> Render(LogEntry line) => Render<LogTable>(parameters => parameters
        .Add(table => table.Lines, [new StoredLog(Guid.CreateVersion7(), line)])
        .Add(table => table.TimeZone, TimeZoneInfo.FindSystemTimeZoneById("Europe/London")));
}
