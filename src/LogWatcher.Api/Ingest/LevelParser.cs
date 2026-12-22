using LogWatcher.Core;

namespace LogWatcher.Api.Ingest;

/// <summary>
/// Understands the level names that common logging libraries use.
/// </summary>
public static class LevelParser
{
    /// <summary>Turns a level name into a severity, ignoring case.</summary>
    /// <returns>The matching severity, or <see cref="LogSeverity.Unknown"/> if there isn't one.</returns>
    public static LogSeverity Parse(string? level) => level?.Trim().ToUpperInvariant() switch
    {
        "TRACE" or "VERBOSE" => LogSeverity.Trace,
        "DEBUG" => LogSeverity.Debug,
        "INFORMATION" or "INFO" => LogSeverity.Information,
        "WARNING" or "WARN" => LogSeverity.Warning,
        "ERROR" or "ERR" => LogSeverity.Error,
        "CRITICAL" or "FATAL" => LogSeverity.Critical,
        _ => LogSeverity.Unknown,
    };
}
