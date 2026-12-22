using LogWatcher.Storage;

namespace LogWatcher.Api.Ingest;

/// <summary>
/// Takes batches off the queue and saves them to Postgres, several at a time when it's busy.
/// </summary>
public sealed partial class IngestWorker(IngestQueue queue, LogWriter writer, ILogger<IngestWorker> logger)
    : BackgroundService
{
    private const int MaxLinesPerWrite = 5_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var batches = await queue.TakeAsync(MaxLinesPerWrite, stoppingToken);
            IReadOnlyList<int> savedLines;
            try
            {
                savedLines = await writer.WriteAsync([.. batches.Select(batch => batch.Batch)], stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // The senders are told that nothing was saved, so they keep these lines and try again
                LogWriteFailed(exception, batches.Count);
                foreach (var batch in batches)
                {
                    batch.MarkFailed(exception);
                }

                continue;
            }

            foreach (var (batch, lines) in batches.Zip(savedLines))
            {
                batch.MarkSaved(lines);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "Couldn't save {Count} batch(es) of logs. The senders will try again.")]
    private partial void LogWriteFailed(Exception exception, int count);
}
