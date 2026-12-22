using System.Threading.Channels;
using LogWatcher.Core;

namespace LogWatcher.Api.Ingest;

/// <summary>A batch that is waiting to be saved.</summary>
public sealed class PendingBatch(IReadOnlyList<LogEntry> entries)
{
    // Without this option, finishing the batch would run the waiting request on the worker's thread
    private readonly TaskCompletionSource _saved = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<LogEntry> Entries => entries;

    /// <summary>Completes once the batch is safely in Postgres, or fails if it couldn't be saved.</summary>
    public Task Saved => _saved.Task;

    public void MarkSaved() => _saved.TrySetResult();

    public void MarkFailed(Exception exception) => _saved.TrySetException(exception);
}

/// <summary>
/// Holds batches in memory between the requests that bring them in and the worker that saves them.
/// It has a fixed size, so a slow database means turning new batches away instead of running out of memory.
/// </summary>
public sealed class IngestQueue(int capacity)
{
    private readonly Channel<PendingBatch> _channel = Channel.CreateBounded<PendingBatch>(
        new BoundedChannelOptions(capacity) { SingleReader = true });

    /// <summary>Adds a batch if there's room, without waiting.</summary>
    /// <returns>False if the queue is full.</returns>
    public bool TryAdd(PendingBatch batch) => _channel.Writer.TryWrite(batch);

    /// <summary>
    /// Waits for at least one batch, then takes whatever else is already there, up to about
    /// <paramref name="maxLines"/> lines.
    /// </summary>
    /// <remarks>
    /// There's no timer to wait for a fuller load. While one load is being saved the next one builds up,
    /// so loads grow by themselves when it's busy and a single batch never waits when it's quiet.
    /// </remarks>
    public async Task<IReadOnlyList<PendingBatch>> TakeAsync(int maxLines, CancellationToken cancellationToken)
    {
        var batches = new List<PendingBatch> { await _channel.Reader.ReadAsync(cancellationToken) };
        var lines = batches[0].Entries.Count;

        while (lines < maxLines && _channel.Reader.TryRead(out var batch))
        {
            batches.Add(batch);
            lines += batch.Entries.Count;
        }

        return batches;
    }
}
