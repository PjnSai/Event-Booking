using System.Threading.RateLimiting;

namespace EventBooking.Web.Security;

// Answers requests that break a limit, and records them so attacks can be spotted.
internal sealed class Refusals(ILogger<Refusals> logger, TimeProvider clock) : IDisposable
{
    // No stylesheet: a slowed address would be refused that too, and the security policy blocks inline styles.
    private const string SlowDownPage = """
        <!DOCTYPE html>
        <html lang="en-GB">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>Slow down a little</title>
        </head>
        <body>
          <main>
            <h1>Too many requests</h1>
            <p>Slow down a little. Try again in a minute.</p>
            <p><a href="/">Back to the poster wall</a></p>
          </main>
        </body>
        </html>
        """;

    // One line a minute for each address, so a flood of requests can't become a flood of logs.
    private readonly PartitionedRateLimiter<string> _slowedLines =
        PartitionedRateLimiter.Create<string, string>(address => RateLimits.OneMinute(address, 1));

    public async ValueTask SlowDownAsync(HttpContext context, CancellationToken cancellationToken)
    {
        using var line = _slowedLines.AttemptAcquire(ClientAddress.Key(context.Connection.RemoteIpAddress));
        if (line.IsAcquired)
        {
            Record(context, "too many requests");
        }

        // The limits count by the minute, so a minute's wait is always enough.
        context.Response.Headers.RetryAfter = "60";
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(SlowDownPage, cancellationToken);
    }

    public async Task TooLongAsync(HttpContext context)
    {
        Record(context, "body too large");
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        await WriteAsync(context, "That's too long.", context.RequestAborted);
    }

    // Writing a reply here also stops the error page being run for it.
    public async Task UnreadableAsync(HttpContext context, int statusCode)
    {
        Record(context, "body could not be read");
        context.Response.StatusCode = statusCode;
        await WriteAsync(context, "That couldn't be read.", context.RequestAborted);
    }

    public void TooSlow(HttpContext context) => Record(context, "took too long");

    public void Dispose() => _slowedLines.Dispose();

    private static Task WriteAsync(HttpContext context, string message, CancellationToken cancellationToken)
    {
        context.Response.ContentType = "text/plain; charset=utf-8";
        return context.Response.WriteAsync(message, cancellationToken);
    }

    // Only the path, never the query string. PathString writes it URL-encoded, so it can't fake a new log line.
    private void Record(HttpContext context, string reason) =>
        logger.LogWarning(
            "Refused: {Reason}. Path {Path}, time {Time:O}, address {Address}.",
            reason,
            context.Request.Path.ToString(),
            clock.GetUtcNow(),
            ClientAddress.Shortened(context.Connection.RemoteIpAddress));
}
