using LogWatcher.Storage;

namespace LogWatcher.Api;

/// <summary>
/// Keeps a partition ready for each of the next few days, and deletes everything that is past retention.
/// </summary>
public sealed partial class MaintenanceService(
    PartitionManager partitions,
    LogWriter writer,
    RetentionPolicy retention,
    TimeProvider timeProvider,
    ILogger<MaintenanceService> logger) : BackgroundService
{
    // A week ahead, so that a few failed runs don't leave new logs with nowhere to go
    private const int DaysAhead = 7;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    // Created here because ExecuteAsync runs on another thread, a moment after the app has started
    private readonly PeriodicTimer _timer = new(Interval, timeProvider);

    /// <summary>
    /// Does the first run before the API starts listening. If that fails there may be no partition
    /// for today, so the error stops the app.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RunOnceAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    public override void Dispose()
    {
        _timer.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (await _timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogRunFailed(exception);
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var oldestDay = retention.GetOldestDay(now);

        await partitions.EnsurePartitionsAsync(
            oldestDay, DateOnly.FromDateTime(now.UtcDateTime).AddDays(DaysAhead), cancellationToken);

        var dropped = await partitions.DropPartitionsBeforeAsync(oldestDay, cancellationToken);
        if (dropped.Count > 0)
        {
            LogDropped(dropped.Count, oldestDay);
        }

        await writer.DeleteBatchIdsBeforeAsync(oldestDay, cancellationToken);
    }

    [LoggerMessage(LogLevel.Information, "Deleted {Count} day(s) of logs from before {OldestDay:yyyy-MM-dd}")]
    private partial void LogDropped(int count, DateOnly oldestDay);

    [LoggerMessage(LogLevel.Error, "Maintenance failed. It will try again in an hour.")]
    private partial void LogRunFailed(Exception exception);
}
