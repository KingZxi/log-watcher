using LogWatcher.Api.Ingest;
using LogWatcher.Core;

namespace LogWatcher.Api.Tests;

public sealed class LevelParserTests
{
    [Theory]
    [InlineData("trace", LogSeverity.Trace)]
    [InlineData("Verbose", LogSeverity.Trace)]
    [InlineData("DEBUG", LogSeverity.Debug)]
    [InlineData("Information", LogSeverity.Information)]
    [InlineData("info", LogSeverity.Information)]
    [InlineData("WARNING", LogSeverity.Warning)]
    [InlineData("warn", LogSeverity.Warning)]
    [InlineData("Error", LogSeverity.Error)]
    [InlineData(" err ", LogSeverity.Error)]
    [InlineData("CRITICAL", LogSeverity.Critical)]
    [InlineData("Fatal", LogSeverity.Critical)]
    [InlineData("VRB", LogSeverity.Trace)]
    [InlineData("dbug", LogSeverity.Debug)]
    [InlineData("INF", LogSeverity.Information)]
    [InlineData("notice", LogSeverity.Information)]
    [InlineData("40", LogSeverity.Warning)]
    [InlineData("fail", LogSeverity.Error)]
    [InlineData("emerg", LogSeverity.Critical)]
    [InlineData("5", LogSeverity.Unknown)]
    [InlineData("loud", LogSeverity.Unknown)]
    [InlineData("", LogSeverity.Unknown)]
    [InlineData(null, LogSeverity.Unknown)]
    public void Parse_UnderstandsCommonNames(string? level, LogSeverity expected) =>
        Assert.Equal(expected, LevelParser.Parse(level));
}
