using System.Globalization;
using System.Text.Json;
using LogWatcher.Core;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace LogWatcher.Api.Ingest;

/// <summary>A batch of log lines from one machine.</summary>
/// <param name="Host">The machine that the lines come from.</param>
/// <param name="Lines">The lines, oldest first.</param>
/// <param name="BatchId">
/// A new id for each batch, and the same one when a batch is sent again, so that it's only saved once.
/// Left out, a batch that is sent twice is saved twice.
/// </param>
public sealed record IngestRequest(string Host, IReadOnlyList<IngestLine> Lines, Guid? BatchId = null);

/// <summary>One line in a batch.</summary>
/// <param name="Message">The text of the line.</param>
/// <param name="Timestamp">When the app wrote it. Left out, it's the time the line arrives.</param>
/// <param name="Level">The level as the app wrote it, such as "warn" or "Information".</param>
/// <param name="Attributes">Any other fields. Values that aren't text are stored as their JSON.</param>
public sealed record IngestLine(
    string Message,
    DateTimeOffset? Timestamp = null,
    string? Level = null,
    IReadOnlyDictionary<string, JsonElement>? Attributes = null);

/// <summary>The answer once a batch is saved.</summary>
/// <param name="Saved">How many lines were saved. 0 if this batch was already saved before.</param>
public sealed record IngestResponse(int Saved);

/// <summary>
/// <c>POST /api/ingest</c>, where apps send their logs.
/// </summary>
public static class IngestEndpoint
{
    /// <summary>The biggest request accepted, after it's been unzipped.</summary>
    public const int MaxRequestBytes = 1024 * 1024;

    /// <summary>Longer messages are cut to this many characters.</summary>
    public const int MaxMessageLength = 64 * 1024;

    /// <summary>The attribute that says how long a message was before it was cut.</summary>
    public const string OriginalLengthAttribute = "original_length";

    /// <summary>The attribute that keeps a level that isn't one of ours.</summary>
    public const string LevelAttribute = "level";

    /// <summary>The rate limiting policy that decides how many requests can be open at once.</summary>
    public const string OpenRequestsPolicy = "ingest";

    private const int MaxHostLength = 255;

    public static void MapIngest(this IEndpointRouteBuilder endpoints) => endpoints
        .MapPost("/api/ingest", HandleAsync)
        .WithTags("Logs")
        .WithSummary("Send a batch of log lines")
        .WithDescription("""
            The answer comes once the lines are in the database, so keep them until then.
            If there's no answer, or it's a 429 or 503, send the same batch again with the same `batchId`.
            """)
        .RequireAuthorization()
        .RequireRateLimiting(OpenRequestsPolicy)
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
        .ProducesProblem(StatusCodes.Status429TooManyRequests)
        .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

    private static async Task<Results<Ok<IngestResponse>, ProblemHttpResult>> HandleAsync(
        IngestRequest request, HttpContext context, IngestQueue queue, TimeProvider timeProvider)
    {
        if (FindMistake(request) is { } mistake)
        {
            return TypedResults.Problem(mistake, statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.Lines.Count == 0)
        {
            return TypedResults.Ok(new IngestResponse(0));
        }

        // The key decides the source, so an app can't send logs as another one
        var source = context.User.Identity!.Name!;
        var receivedAt = timeProvider.GetUtcNow();
        var batch = new PendingBatch(new LogBatch(
            request.BatchId ?? Guid.NewGuid(),
            source,
            receivedAt,
            [.. request.Lines.Select(line => ToEntry(line, source, request.Host, receivedAt))]));

        if (!queue.TryAdd(batch))
        {
            // Only happens if senders gave up waiting, because their requests are gone but their batches aren't
            return TypedResults.Problem(
                "Too many logs are waiting to be saved.", statusCode: StatusCodes.Status429TooManyRequests);
        }

        try
        {
            // The sender deletes its copy when it gets our answer, so only answer once the lines are in Postgres
            return TypedResults.Ok(new IngestResponse(await batch.Saved.WaitAsync(context.RequestAborted)));
        }
        catch (Exception) when (batch.Saved.IsFaulted)
        {
            return TypedResults.Problem(
                "The logs couldn't be saved.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static string? FindMistake(IngestRequest request)
    {
        if (request.Host.Length is 0 or > MaxHostLength)
        {
            return $"The host needs between 1 and {MaxHostLength} characters.";
        }

        // The JSON reader refuses a null field, but not a null inside a list
        if (request.Lines.Any(line => line is null))
        {
            return "A line can't be null.";
        }

        // Most likely a sender that forgot to set the id. Every batch after its first would be skipped.
        return request.BatchId == Guid.Empty ? "The batch id can't be all zeros." : null;
    }

    private static LogEntry ToEntry(IngestLine line, string source, string host, DateTimeOffset receivedAt)
    {
        var message = line.Message;
        var level = LevelParser.Parse(line.Level);
        var attributes = line.Attributes?.ToDictionary(attribute => attribute.Key, attribute => ToText(attribute.Value));

        if (level == LogSeverity.Unknown && !string.IsNullOrWhiteSpace(line.Level))
        {
            attributes ??= [];
            attributes.TryAdd(LevelAttribute, line.Level);
        }

        if (message.Length > MaxMessageLength)
        {
            // If it's already there, the sender has cut the message as well and knows the real length
            attributes ??= [];
            attributes.TryAdd(OriginalLengthAttribute, message.Length.ToString(CultureInfo.InvariantCulture));
            message = message[..MaxMessageLength];
        }

        return new LogEntry(
            line.Timestamp ?? receivedAt,
            receivedAt,
            source,
            host,
            level,
            message,
            attributes);
    }

    private static string ToText(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return value.GetRawText();
        }

        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // Half an emoji, written as an escape code. Keep the escape code.
            return value.GetRawText();
        }
    }
}
