using LogWatcher.Core;

namespace LogWatcher.Storage;

/// <summary>Where a line is in the results. The id is there because lines can have the same timestamp.</summary>
public readonly record struct LogPosition(DateTimeOffset Timestamp, Guid Id);

/// <summary>One page of results.</summary>
/// <param name="Lines">The lines, newest first.</param>
/// <param name="Next">Where the next page starts, or null if this is the last one.</param>
public sealed record LogPage(IReadOnlyList<StoredLog> Lines, LogPosition? Next);

/// <summary>A log line as it is in the database.</summary>
public sealed record StoredLog(Guid Id, LogEntry Entry);
