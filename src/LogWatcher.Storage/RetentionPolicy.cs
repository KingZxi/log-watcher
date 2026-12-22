namespace LogWatcher.Storage;

/// <summary>
/// How long logs are kept, and so which timestamps have a partition to go in.
/// </summary>
public sealed record RetentionPolicy(int DaysToKeep = 14)
{
    /// <summary>Full days kept, on top of the current one.</summary>
    public int DaysToKeep { get; } = DaysToKeep >= 1
        ? DaysToKeep
        : throw new ArgumentOutOfRangeException(nameof(DaysToKeep), DaysToKeep, "Keep logs for at least one day.");

    /// <summary>The oldest UTC day that is still kept.</summary>
    public DateOnly GetOldestDay(DateTimeOffset now) => ToUtcDay(now).AddDays(-DaysToKeep);

    /// <summary>
    /// Whether a line can be stored under its own timestamp. Tomorrow is allowed because
    /// the sender's clock may run a little ahead of ours around midnight.
    /// </summary>
    public bool Covers(DateTimeOffset timestamp, DateTimeOffset now)
    {
        var day = ToUtcDay(timestamp);
        return day >= GetOldestDay(now) && day <= ToUtcDay(now).AddDays(1);
    }

    private static DateOnly ToUtcDay(DateTimeOffset value) => DateOnly.FromDateTime(value.UtcDateTime);
}
