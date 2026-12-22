namespace LogWatcher.Core;

/// <summary>
/// A single log line as sent by the agent.
/// </summary>
public sealed record LogEntry(
    DateTimeOffset Timestamp,
    string Source,
    string Host,
    LogSeverity Severity,
    string Message);
