using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using LogWatcher.Api.Ingest;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;

namespace LogWatcher.Api.Tests;

public sealed class IngestTelemetryTests(PostgresFixture postgres)
{
    private static readonly IngestRequest Request =
        new("laptop", [new IngestLine("one"), new IngestLine("two")], Guid.CreateVersion7());

    [Fact]
    public async Task Saving_CountsTheLinesOfEachAppOnce()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = await api.CreateClientForAsync("shop");
        var meters = api.Services.GetRequiredService<IMeterFactory>();
        using var lines = new MetricCollector<long>(meters, IngestTelemetry.Name, "logwatcher.ingest.lines");
        using var duration = new MetricCollector<double>(meters, IngestTelemetry.Name, "logwatcher.ingest.save.duration");
        using var waiting = new MetricCollector<int>(meters, IngestTelemetry.Name, "logwatcher.ingest.queue.length");

        await SendAsync(client);
        await SendAsync(client);
        await duration.WaitForMeasurementsAsync(2, TimeSpan.FromSeconds(10));
        waiting.RecordObservableInstruments();

        // The second time, the batch is already there
        Assert.Equal([2, 0], lines.GetMeasurementSnapshot().Select(measurement => measurement.Value));
        Assert.All(lines.GetMeasurementSnapshot(), measurement => Assert.Equal("shop", measurement.Tags["source"]));
        Assert.All(duration.GetMeasurementSnapshot(), measurement => Assert.InRange(measurement.Value, 0.0001, 10));
        Assert.Equal(0, waiting.LastMeasurement?.Value);
    }

    [Fact]
    public async Task Saving_IsPartOfTheTraceOfTheRequest()
    {
        await using var database = await postgres.CreateDatabaseAsync();
        await using var api = new ApiFactory(database, DateTimeOffset.UtcNow);
        using var client = await api.CreateClientForAsync("shop");
        var trace = ActivityTraceId.CreateRandom();
        var seen = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = seen.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);
        client.DefaultRequestHeaders.Add("traceparent", $"00-{trace}-{ActivitySpanId.CreateRandom()}-01");

        await SendAsync(client);
        bool IsOurs(Activity activity) => activity.OperationName == "save logs" && activity.TraceId == trace;
        SpinWait.SpinUntil(() => seen.Any(IsOurs), TimeSpan.FromSeconds(10));

        var save = Assert.Single(seen, IsOurs);
        Assert.Contains(seen, activity => activity.Source.Name == "Npgsql" && activity.ParentSpanId == save.SpanId);
    }

    private static async Task SendAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(
            new Uri("/api/ingest", UriKind.Relative), Request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
