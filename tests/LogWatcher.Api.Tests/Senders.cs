using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using LogWatcher.Api.Ingest;

namespace LogWatcher.Api.Tests;

/// <summary>
/// Several apps sending logs at once, the way the agent will: each one sends the same batch
/// again and again until it's confirmed, and only then moves on to the next.
/// </summary>
public sealed class Senders(HttpClient client)
{
    private const int Count = 8;
    private const int LinesPerBatch = 100;

    /// <summary>Every answer that wasn't a 200, and how often it came. 0 means that there was no answer at all.</summary>
    public ConcurrentDictionary<HttpStatusCode, int> Refusals { get; } = new();

    /// <summary>Sends numbered lines until <paramref name="lines"/> of them are confirmed.</summary>
    public Task SendAsync(int lines) => Task.WhenAll(Enumerable.Range(0, Count).Select(async sender =>
    {
        for (var line = sender * LinesPerBatch; line < lines; line += Count * LinesPerBatch)
        {
            await SendUntilConfirmedAsync(new IngestRequest(
                "laptop",
                [.. Enumerable.Range(line, LinesPerBatch).Select(number => new IngestLine($"Line {number}"))],
                BatchId: Guid.CreateVersion7()));
        }
    }));

    private async Task SendUntilConfirmedAsync(IngestRequest batch)
    {
        while (true)
        {
            var answer = await TrySendAsync(batch);
            if (answer == HttpStatusCode.OK)
            {
                return;
            }

            Refusals.AddOrUpdate(answer, 1, (_, count) => count + 1);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    private async Task<HttpStatusCode> TrySendAsync(IngestRequest batch)
    {
        try
        {
            using var response = await client.PostAsJsonAsync(
                new Uri("/api/ingest", UriKind.Relative), batch, TestContext.Current.CancellationToken);
            return response.StatusCode;
        }
        catch (HttpRequestException)
        {
            return 0;
        }
    }
}
