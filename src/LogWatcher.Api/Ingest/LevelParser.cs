using LogWatcher.Core;

namespace LogWatcher.Api.Ingest;

/// <summary>
/// Understands the level names that common logging libraries use.
/// </summary>
/// <remarks>
/// Includes the short names of Serilog ("INF") and the .NET console ("fail"), those of nginx ("emerg"),
/// and the numbers of Pino, a library for Node.js.
/// </remarks>
public static class LevelParser
{
    /// <summary>Turns a level name into a severity, ignoring case.</summary>
    /// <returns>The matching severity, or <see cref="LogSeverity.Unknown"/> if there isn't one.</returns>
    public static LogSeverity Parse(string? level) => level?.Trim().ToUpperInvariant() switch
    {
        "TRACE" or "TRCE" or "VERBOSE" or "VRB" or "10" => LogSeverity.Trace,
        "DEBUG" or "DBUG" or "DBG" or "20" => LogSeverity.Debug,
        "INFORMATION" or "INFO" or "INF" or "NOTICE" or "30" => LogSeverity.Information,
        "WARNING" or "WARN" or "WRN" or "40" => LogSeverity.Warning,
        "ERROR" or "ERR" or "FAIL" or "50" => LogSeverity.Error,
        "CRITICAL" or "CRIT" or "FATAL" or "FTL" or "ALERT" or "EMERG" or "60" => LogSeverity.Critical,
        _ => LogSeverity.Unknown,
    };
}
