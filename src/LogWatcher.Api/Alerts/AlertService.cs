using LogWatcher.Storage;

namespace LogWatcher.Api.Alerts;

/// <summary>
/// Checks every few seconds whether something is wrong. Starts an alert when it is, and ends it when it's fine again.
/// </summary>
public sealed partial class AlertService(
    AlertOptions options,
    AlertStore store,
    LogActivity activity,
    TimeProvider timeProvider,
    ILogger<AlertService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private readonly IReadOnlyList<AlertRule> _rules =
    [
        .. options.Quiet.Select(quiet => new QuietRule(quiet, activity, timeProvider.GetUtcNow())),
        .. options.Errors.Select(errors => new ErrorsRule(errors, activity)),
    ];

    // Created here because ExecuteAsync runs on another thread, a moment after the app has started
    private readonly PeriodicTimer _timer = new(Interval, timeProvider);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.EndAllExceptAsync([.. _rules.Select(rule => rule.Name)], timeProvider.GetUtcNow(), cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _timer.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (_rules.Count > 0 && await _timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var rule in _rules)
            {
                try
                {
                    await CheckAsync(rule, stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // Not knowing isn't the same as fine, so an open alert stays open
                    LogCheckFailed(exception, rule.Name);
                }
            }
        }
    }

    private async Task CheckAsync(AlertRule rule, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var result = await rule.CheckAsync(now, cancellationToken);
        if (result.Status == CheckStatus.Wrong
            && await store.StartAsync(rule.Name, result.Problem, now, cancellationToken) is { } started)
        {
            LogStarted(started.Message);
        }

        if (result.Status == CheckStatus.Fine
            && await store.EndAsync(rule.Name, now, cancellationToken) is { } ended)
        {
            LogEnded(ended.Message);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Alert: {Problem}")]
    private partial void LogStarted(string problem);

    [LoggerMessage(LogLevel.Information, "Over: {Problem}")]
    private partial void LogEnded(string problem);

    [LoggerMessage(LogLevel.Error, "Couldn't check \"{Rule}\". It will try again in a few seconds.")]
    private partial void LogCheckFailed(Exception exception, string rule);
}
