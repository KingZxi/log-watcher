namespace LogWatcher.Storage;

/// <summary>
/// How long logs are kept, and so which timestamps have a partition to go in.
/// </summary>
/// <param name="DaysToKeep">Full days kept, on top of the current one.</param>
public sealed record RetentionPolicy(int DaysToKeep = 14)
{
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
