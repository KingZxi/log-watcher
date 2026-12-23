using System.Net;
using System.Net.Http.Json;

namespace LogGen;

/// <summary>
/// Sends lines to the API in batches, several at a time.
/// </summary>
public sealed class LogSender(HttpClient client, TextWriter messages)
{
    private const int LinesPerBatch = 500;
    private const int BatchesAtOnce = 8;

    /// <summary>Sends all lines, and keeps trying while the API is busy or can't be reached.</summary>
    /// <exception cref="HttpRequestException">The API refused a batch, so sending it again won't help.</exception>
    public Task SendAsync(IEnumerable<LogLine> lines, CancellationToken cancellationToken) => Parallel.ForEachAsync(
        lines.Chunk(LinesPerBatch),
        new ParallelOptions { MaxDegreeOfParallelism = BatchesAtOnce, CancellationToken = cancellationToken },
        async (batch, token) => await SendBatchAsync(batch, token));

    private async Task SendBatchAsync(LogLine[] lines, CancellationToken cancellationToken)
    {
        // The same id every time, so that a batch is only saved once if just the answer got lost
        var batch = new { batchId = Guid.CreateVersion7(), host = Environment.MachineName, lines };
        while (!await TrySendAsync(batch, cancellationToken))
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }

    private async Task<bool> TrySendAsync<T>(T batch, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.PostAsJsonAsync(
                new Uri("/api/ingest", UriKind.Relative), batch, cancellationToken);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                await messages.WriteLineAsync($"The API is busy ({(int)response.StatusCode}). Trying again.");
                return false;
            }

            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (HttpRequestException exception) when (exception.StatusCode is null)
        {
            await messages.WriteLineAsync($"Can't reach the API ({exception.Message}). Trying again.");
            return false;
        }
    }
}
