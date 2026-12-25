namespace EventBooking.Web.Routing;

public enum Access
{
    Anyone
}

public sealed record RouteEntry(string Pattern, Access Access);

// Every page and endpoint, and who can reach it. A new one must be added here or it's refused.
public static class RouteList
{
    public static IReadOnlyList<RouteEntry> All { get; } =
    [
        new("/", Access.Anyone),
        new("/health", Access.Anyone),
        new("/status/{code:int?}", Access.Anyone),
    ];

    internal static bool Includes(Endpoint endpoint) =>
        endpoint is RouteEndpoint route
        && All.Any(entry => entry.Pattern == "/" + route.RoutePattern.RawText?.TrimStart('/'));
}
