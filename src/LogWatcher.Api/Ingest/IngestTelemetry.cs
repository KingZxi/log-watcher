using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LogWatcher.Api.Ingest;

/// <summary>
/// Measures how saving logs is going: how many lines, how long it takes, and how many batches are waiting.
/// </summary>
public sealed class IngestTelemetry
{
    /// <summary>What the metrics and traces from this class are found under.</summary>
    public const string Name = "LogWatcher.Ingest";

    private static readonly ActivitySource Activities = new(Name);

    private readonly Counter<long> _lines;
    private readonly Histogram<double> _saveDuration;

    public IngestTelemetry(IMeterFactory meters, IngestQueue queue)
    {
        ArgumentNullException.ThrowIfNull(meters);

        var meter = meters.Create(Name);
        _lines = meter.CreateCounter<long>("logwatcher.ingest.lines", "{line}", "Lines saved to the database");
        _saveDuration = meter.CreateHistogram(
            "logwatcher.ingest.save.duration",
            "s",
            "How long it takes to save the batches that were waiting",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10],
            });
        meter.CreateObservableGauge("logwatcher.ingest.queue.length", () => queue.Count, "{batch}", "Batches waiting to be saved");
        meter.CreateObservableGauge("logwatcher.ingest.queue.capacity", () => queue.Capacity, "{batch}", "Batches that fit in the queue");
    }

    /// <summary>Starts the part of a trace that shows the saving. Dispose it when that's done.</summary>
    /// <remarks>
    /// Batches are saved together, but a trace belongs to one request. It's shown in the trace of the first one,
    /// with links to the others.
    /// </remarks>
    /// <returns>Null when nobody is collecting traces.</returns>
    public static Activity? StartSave(IReadOnlyList<PendingBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);

        return Activities.StartActivity(
            "save logs",
            ActivityKind.Internal,
            batches[0].Request,
            tags: [new("logwatcher.batches", batches.Count)],
            links: batches.Skip(1).Select(batch => new ActivityLink(batch.Request)));
    }

    /// <summary>Counts what was saved.</summary>
    /// <param name="batches">The batches that were saved together.</param>
    /// <param name="savedLines">How many lines were saved from each of them.</param>
    /// <param name="duration">How long that took.</param>
    public void Saved(IReadOnlyList<PendingBatch> batches, IReadOnlyList<int> savedLines, TimeSpan duration)
    {
        foreach (var (batch, lines) in batches.Zip(savedLines))
        {
            _lines.Add(lines, new KeyValuePair<string, object?>("source", batch.Batch.Source));
        }

        _saveDuration.Record(duration.TotalSeconds);
    }
}
