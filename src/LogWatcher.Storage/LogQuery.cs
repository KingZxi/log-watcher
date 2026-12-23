using LogWatcher.Core;

namespace LogWatcher.Storage;

/// <summary>What to search for. A filter that is left out matches everything.</summary>
/// <param name="From">The start of the time range.</param>
/// <param name="To">The end of the time range. A line at exactly this time isn't included.</param>
/// <param name="Source">Only lines from this app.</param>
/// <param name="MinimumSeverity">Only lines that are at least this serious.</param>
/// <param name="Text">Only lines with this text anywhere in the message, in capitals or not.</param>
/// <param name="Before">Only lines older than this one. Set it to <see cref="LogPage.Next"/> for the next page.</param>
public sealed record LogQuery(
    DateTimeOffset From,
    DateTimeOffset To,
    string? Source = null,
    LogSeverity? MinimumSeverity = null,
    string? Text = null,
    LogPosition? Before = null)
{
    /// <summary>The index works with groups of three characters, so it can't help with a shorter text.</summary>
    public const int MinimumTextLength = 3;

    /// <summary>The most lines that one page can have.</summary>
    public int PageSize { get; init; } = 100;
}
