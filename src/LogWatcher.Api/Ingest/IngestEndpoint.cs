using System.Globalization;
using System.Text.Json;
using LogWatcher.Core;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace LogWatcher.Api.Ingest;

/// <summary>A batch of log lines from one machine.</summary>
/// <param name="Host">The machine that the lines come from.</param>
/// <param name="Lines">The lines, oldest first.</param>
public sealed record IngestRequest(string Host, IReadOnlyList<IngestLine> Lines);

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
/// <param name="Saved">How many lines were saved.</param>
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

    private const int MaxHostLength = 255;

    public static void MapIngest(this IEndpointRouteBuilder endpoints) => endpoints
        .MapPost("/api/ingest", HandleAsync)
        .RequireAuthorization()
        .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes));

    private static async Task<Results<Ok<IngestResponse>, ProblemHttpResult>> HandleAsync(
        IngestRequest request, HttpContext context, IngestQueue queue, TimeProvider timeProvider)
    {
        if (request.Host.Length is 0 or > MaxHostLength)
        {
            return TypedResults.Problem(
                $"The host needs between 1 and {MaxHostLength} characters.", statusCode: StatusCodes.Status400BadRequest);
        }

        // The key decides the source, so an app can't send logs as another one
        var source = context.User.Identity!.Name!;
        var receivedAt = timeProvider.GetUtcNow();
        var batch = new PendingBatch([.. request.Lines.Select(line => ToEntry(line, source, request.Host, receivedAt))]);

        if (batch.Entries.Count == 0)
        {
            return TypedResults.Ok(new IngestResponse(0));
        }

        if (!queue.TryAdd(batch))
        {
            return TryAgainLater(context, StatusCodes.Status429TooManyRequests, "Too many logs are waiting to be saved.");
        }

        try
        {
            // The sender deletes its copy when it gets our answer, so only answer once the lines are in Postgres
            await batch.Saved.WaitAsync(context.RequestAborted);
        }
        catch (Exception) when (batch.Saved.IsFaulted)
        {
            return TryAgainLater(context, StatusCodes.Status503ServiceUnavailable, "The logs couldn't be saved.");
        }

        return TypedResults.Ok(new IngestResponse(batch.Entries.Count));
    }

    private static ProblemHttpResult TryAgainLater(HttpContext context, int statusCode, string detail)
    {
        context.Response.Headers.RetryAfter = "1";
        return TypedResults.Problem(detail, statusCode: statusCode);
    }

    private static LogEntry ToEntry(IngestLine line, string source, string host, DateTimeOffset receivedAt)
    {
        var message = line.Message;
        var attributes = line.Attributes?.ToDictionary(attribute => attribute.Key, attribute => ToText(attribute.Value));

        if (message.Length > MaxMessageLength)
        {
            attributes ??= [];
            attributes[OriginalLengthAttribute] = message.Length.ToString(CultureInfo.InvariantCulture);
            message = message[..MaxMessageLength];
        }

        return new LogEntry(
            line.Timestamp ?? receivedAt,
            receivedAt,
            source,
            host,
            LevelParser.Parse(line.Level),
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
