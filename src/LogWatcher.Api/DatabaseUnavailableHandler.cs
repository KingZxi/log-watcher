using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace LogWatcher.Api;

/// <summary>
/// Answers 503 when Postgres can't be reached, so that senders know to keep their logs and try again.
/// </summary>
public sealed partial class DatabaseUnavailableHandler(
    IProblemDetailsService problemDetails, ILogger<DatabaseUnavailableHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // Any other database error is a bug of ours, and those stay a 500
        if (exception is not NpgsqlException { IsTransient: true })
        {
            return false;
        }

        // Every request fails like this during an outage, so leave the stack trace out
        LogDatabaseUnavailable(exception.Message);

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        httpContext.Response.Headers.RetryAfter = "1";
        await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Detail = "The database isn't available right now." },
        });
        return true;
    }

    [LoggerMessage(LogLevel.Error, "The database isn't available: {Reason}")]
    private partial void LogDatabaseUnavailable(string reason);
}
