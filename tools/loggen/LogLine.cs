namespace LogGen;

/// <summary>One made-up log line, with the names that the API expects.</summary>
public sealed record LogLine(
    DateTimeOffset Timestamp, string Level, string Message, IReadOnlyDictionary<string, object> Attributes);
