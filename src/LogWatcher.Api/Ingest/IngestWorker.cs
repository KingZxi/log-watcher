using System.Diagnostics;
using LogWatcher.Storage;
using Npgsql;

namespace LogWatcher.Api.Ingest;

/// <summary>
/// Takes batches off the queue and saves them to Postgres, several at a time when it's busy.
/// </summary>
/// <remarks>
/// When the app is asked to stop, the web server stops first and waits for its open requests.
/// Those requests are waiting for this worker, so it's only stopped once the queue has been dealt with.
/// </remarks>
public sealed partial class IngestWorker(
    IngestQueue queue, LogWriter writer, IngestTelemetry telemetry, ILogger<IngestWorker> logger)
    : BackgroundService
{
    private const int MaxLinesPerWrite = 5_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await SaveAsync(await queue.TakeAsync(MaxLinesPerWrite, stoppingToken), stoppingToken);
        }
    }

    private async Task SaveAsync(IReadOnlyList<PendingBatch> batches, CancellationToken stoppingToken)
    {
        using var activity = IngestTelemetry.StartSave(batches);
        var started = Stopwatch.GetTimestamp();

        try
        {
            var savedLines = await writer.WriteAsync([.. batches.Select(batch => batch.Batch)], stoppingToken);
            foreach (var (batch, lines) in batches.Zip(savedLines))
            {
                batch.MarkSaved(lines);
            }

            telemetry.Saved(batches, savedLines, Stopwatch.GetElapsedTime(started));
        }
        catch (PostgresException exception) when (batches.Count > 1 && !exception.IsTransient)
        {
            // Postgres refused something in one of these batches. Save them one by one, so that the rest get through.
            foreach (var batch in batches)
            {
                await SaveAsync([batch], stoppingToken);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // The senders are told that nothing was saved, so they keep these lines and try again
            LogWriteFailed(exception, batches.Count);
            activity?.SetStatus(ActivityStatusCode.Error);
            foreach (var batch in batches)
            {
                batch.MarkFailed(exception);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Couldn't save {Count} batch(es) of logs. The senders will try again.")]
    private partial void LogWriteFailed(Exception exception, int count);
}
