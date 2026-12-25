using System.Threading.RateLimiting;

namespace EventBooking.Web.Security;

internal static class RateLimits
{
    // Each request must pass the limit on all requests, and a search must pass the search limit too.
    public static PartitionedRateLimiter<HttpContext> PerAddress(int requests, int searches) =>
        PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(context => OneMinute(Visitor(context), requests)),
            PartitionedRateLimiter.Create<HttpContext, string>(context => IsSearch(context.Request)
                ? OneMinute(Visitor(context), searches)
                : RateLimitPartition.GetNoLimiter("")));

    // A separate count for each key, starting again every 60 seconds. Nothing waits in a queue.
    public static RateLimitPartition<string> OneMinute(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });

    // The connection's own address. Headers such as X-Forwarded-For can be typed by anyone.
    private static string Visitor(HttpContext context) => ClientAddress.Key(context.Connection.RemoteIpAddress);

    // Trimming the slashes means "//" can't be used to dodge the search limit.
    private static bool IsSearch(HttpRequest request) =>
        request.Path.Value?.Trim('/') is "" && !string.IsNullOrEmpty(request.Query["q"]);
}
