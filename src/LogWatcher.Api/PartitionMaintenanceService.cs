using LogWatcher.Storage;

namespace LogWatcher.Api;

/// <summary>
/// Keeps a partition ready for each of the next few days and drops the ones that are past retention.
/// </summary>
public sealed partial class PartitionMaintenanceService(
    PartitionManager partitions,
    RetentionPolicy retention,
    TimeProvider timeProvider,
    ILogger<PartitionMaintenanceService> logger) : BackgroundService
{
    // A week ahead, so that a few failed runs don't leave new logs with nowhere to go
    private const int DaysAhead = 7;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    /// <summary>
    /// Does the first run before the API starts listening. If that fails there may be no partition
    /// for today, so the error stops the app.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RunOnceAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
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
    }

    [LoggerMessage(LogLevel.Information, "Deleted {Count} day(s) of logs from before {OldestDay:yyyy-MM-dd}")]
    private partial void LogDropped(int count, DateOnly oldestDay);

    [LoggerMessage(LogLevel.Error, "Partition maintenance failed. It will try again in an hour.")]
    private partial void LogRunFailed(Exception exception);
}
