using LogWatcher.Storage;

namespace LogWatcher.Api.Alerts;

public enum CheckStatus
{
    /// <summary>Everything is fine, so an open alert is over.</summary>
    Fine,

    /// <summary>It's too early to say. An open alert stays open, and there's no new one.</summary>
    NotSure,

    /// <summary>Something is wrong.</summary>
    Wrong,
}

/// <summary>What a check found out.</summary>
/// <param name="Status">Whether something is wrong.</param>
/// <param name="Problem">What's wrong, for people.</param>
public sealed record CheckResult(CheckStatus Status, string Problem = "");

/// <summary>Something that can go wrong, and how to find out.</summary>
/// <param name="name">Says which rule an alert belongs to. It has to stay the same after a restart.</param>
public abstract class AlertRule(string name)
{
    public string Name => name;

    /// <summary>Finds out whether something is wrong right now.</summary>
    public abstract Task<CheckResult> CheckAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>An app that should always be logging something has stopped.</summary>
public sealed class QuietRule(QuietOptions options, LogActivity activity, DateTimeOffset startedAt)
    : AlertRule($"quiet: {options.Source}")
{
    private readonly TimeSpan _limit = TimeSpan.FromMinutes(options.Minutes);

    public override async Task<CheckResult> CheckAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Without any lines, the app isn't set up yet or it was quiet for so long that they're all deleted
        if (await activity.GetLastTimeAsync(options.Source, now, cancellationToken) is not { } last)
        {
            return new CheckResult(CheckStatus.NotSure);
        }

        if (now - last < _limit)
        {
            return new CheckResult(CheckStatus.Fine);
        }

        // While we weren't running nobody could send anything, so first give them the time to catch up
        return now - startedAt < _limit
            ? new CheckResult(CheckStatus.NotSure)
            : new CheckResult(CheckStatus.Wrong, $"{options.Source} hasn't logged anything for {options.Minutes} min. The last line is from {last:yyyy-MM-dd HH:mm:ss} UTC.");
    }
}

/// <summary>An app logs too many errors.</summary>
public sealed class ErrorsRule(ErrorsOptions options, LogActivity activity) : AlertRule($"errors: {options.Source}")
{
    public override async Task<CheckResult> CheckAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var count = await activity.CountErrorsAsync(
            options.Source, now.AddMinutes(-options.Minutes), now, cancellationToken);
        return count >= options.Count
            ? new CheckResult(CheckStatus.Wrong, $"{options.Source} logged {count} errors in {options.Minutes} min.")
            : new CheckResult(CheckStatus.Fine);
    }
}
