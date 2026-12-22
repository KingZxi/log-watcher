namespace LogWatcher.Core;

/// <summary>
/// How serious a log line is. Named to avoid clashing with
/// <c>Microsoft.Extensions.Logging.LogLevel</c>, which ASP.NET Core imports everywhere.
/// </summary>
/// <remarks>The numbers are stored in the database, so don't reorder or reuse them.</remarks>
public enum LogSeverity
{
    /// <summary>The line had no level, or one the agent didn't recognise.</summary>
    Unknown = 0,
    Trace = 1,
    Debug = 2,
    Information = 3,
    Warning = 4,
    Error = 5,
    Critical = 6,
}
