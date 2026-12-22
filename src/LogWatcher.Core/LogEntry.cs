namespace LogWatcher.Core;

/// <summary>
/// A single log line, ready to be stored.
/// </summary>
/// <param name="Timestamp">When the app wrote the line, according to the app.</param>
/// <param name="ReceivedAt">When Log Watcher received it, according to our own clock.</param>
/// <param name="Source">The app the line came from.</param>
/// <param name="Host">The machine the app runs on.</param>
/// <param name="Severity">How serious the line is.</param>
/// <param name="Message">The text of the line.</param>
/// <param name="Attributes">Any other fields on the line, such as a request id. Values are kept as text.</param>
public sealed record LogEntry(
    DateTimeOffset Timestamp,
    DateTimeOffset ReceivedAt,
    string Source,
    string Host,
    LogSeverity Severity,
    string Message,
    IReadOnlyDictionary<string, string>? Attributes = null);
