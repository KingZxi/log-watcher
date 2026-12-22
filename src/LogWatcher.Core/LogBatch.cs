namespace LogWatcher.Core;

/// <summary>
/// Log lines that one app sent together. They're saved all together or not at all.
/// </summary>
/// <param name="Id">Tells a batch that is sent again apart from a new one. Unique within its source.</param>
/// <param name="Source">The app that sent the batch.</param>
/// <param name="ReceivedAt">When the API received it.</param>
/// <param name="Entries">The lines, oldest first.</param>
public sealed record LogBatch(Guid Id, string Source, DateTimeOffset ReceivedAt, IReadOnlyList<LogEntry> Entries);
