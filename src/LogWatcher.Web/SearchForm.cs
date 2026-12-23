using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using LogWatcher.Core;
using LogWatcher.Storage;

namespace LogWatcher.Web;

/// <summary>
/// The filters as they are in the address of the page. Anyone can type anything there.
/// </summary>
public sealed record SearchForm
{
    public const string DefaultRange = "24h";
    public const string CustomRange = "custom";

    /// <summary>The time ranges to choose from. No length means everything there is.</summary>
    public static readonly IReadOnlyList<(string Value, string Label, TimeSpan? Length)> Ranges =
    [
        ("15m", "Last 15 minutes", TimeSpan.FromMinutes(15)),
        ("1h", "Last hour", TimeSpan.FromHours(1)),
        (DefaultRange, "Last 24 hours", TimeSpan.FromHours(24)),
        ("7d", "Last 7 days", TimeSpan.FromDays(7)),
        ("all", "All logs", null),
    ];

    // Browsers leave the seconds out when they are zero
    private static readonly string[] TimeFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];

    /// <summary>One of <see cref="Ranges"/>, or <see cref="CustomRange"/> to use <see cref="From"/> and <see cref="To"/>.</summary>
    public string Range
    {
        get;
        init => field = string.IsNullOrEmpty(value) ? DefaultRange : value;
    } = DefaultRange;

    public string? From { get; init; }

    public string? To { get; init; }

    public string? Source { get; init; }

    public string? Level { get; init; }

    public string? Text { get; init; }

    /// <summary>Where the previous page ended, as written by <see cref="FormatPosition"/>.</summary>
    public string? Before { get; init; }

    /// <summary>Turns a position into text for the address of the next page.</summary>
    public static string FormatPosition(LogPosition position) => $"{position.Timestamp.UtcDateTime:O}_{position.Id}";

    /// <summary>Turns the filters into a query.</summary>
    /// <param name="clock">Has the current time, and the time zone that <see cref="From"/> and <see cref="To"/> are in.</param>
    /// <param name="query">The query, if everything is filled in correctly.</param>
    /// <param name="problem">What to tell the user otherwise.</param>
    public bool TryCreateQuery(
        TimeProvider clock,
        [NotNullWhen(true)] out LogQuery? query,
        [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(clock);
        query = null;

        if (!TryGetRange(clock, out var from, out var to, out problem))
        {
            return false;
        }

        LogSeverity? level = null;
        if (!string.IsNullOrEmpty(Level))
        {
            // Enum.TryParse isn't enough, because it also takes numbers
            if (!Enum.GetNames<LogSeverity>().Contains(Level))
            {
                problem = $"There's no level called \"{Level}\".";
                return false;
            }

            level = Enum.Parse<LogSeverity>(Level);
        }

        var text = Clean(Text);
        if (text is { Length: < LogQuery.MinimumTextLength })
        {
            problem = $"Type at least {LogQuery.MinimumTextLength} characters to search for.";
            return false;
        }

        LogPosition? before = null;
        if (!string.IsNullOrEmpty(Before) && !TryParsePosition(Before, out before))
        {
            problem = "This link is incomplete. Search again to start from the newest lines.";
            return false;
        }

        query = new LogQuery(from, to)
        {
            Source = Clean(Source),
            MinimumSeverity = level,
            Text = text,
            Before = before,
        };
        return true;
    }

    // Postgres can't store zero characters, so they're left out of the logs and have to be left out here
    private static string? Clean(string? value)
    {
        value = value?.Replace("\0", "", StringComparison.Ordinal).Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private bool TryGetRange(
        TimeProvider clock,
        out DateTimeOffset from,
        out DateTimeOffset to,
        [NotNullWhen(false)] out string? problem)
    {
        problem = null;
        from = DateTimeOffset.UnixEpoch;
        to = clock.GetUtcNow();

        if (Range != CustomRange)
        {
            var range = Ranges.FirstOrDefault(range => range.Value == Range);
            if (range.Value is null)
            {
                problem = $"There's no time range called \"{Range}\".";
                return false;
            }

            if (range.Length is { } length)
            {
                from = to - length;
            }

            return true;
        }

        if (!TryParseTime(From, clock.LocalTimeZone, ref from) || !TryParseTime(To, clock.LocalTimeZone, ref to))
        {
            problem = "Fill in the times as a date and a time, such as 2026-01-31T18:30.";
            return false;
        }

        if (from >= to)
        {
            problem = "The start of the time range has to be before the end.";
            return false;
        }

        return true;
    }

    // An empty time isn't a problem, and leaves that side of the range open
    private static bool TryParseTime(string? text, TimeZoneInfo timeZone, ref DateTimeOffset time)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        // At the first and last year there is, adding the time zone could go past the limits of a DateTime
        if (!DateTime.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            || local.Year is 1 or 9999)
        {
            return false;
        }

        time = new DateTimeOffset(local, timeZone.GetUtcOffset(local));
        return true;
    }

    private static bool TryParsePosition(string text, out LogPosition? position)
    {
        position = null;
        if (text.Split('_') is not [var time, var id]
            || !DateTimeOffset.TryParseExact(
                time, "O", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
            || !Guid.TryParse(id, out var guid))
        {
            return false;
        }

        position = new LogPosition(timestamp, guid);
        return true;
    }
}
