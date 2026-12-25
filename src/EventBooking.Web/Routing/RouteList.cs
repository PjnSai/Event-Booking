namespace EventBooking.Web.Routing;

public enum Access
{
    Anyone
}

public sealed record RouteEntry(string Pattern, Access Access);

public static class RouteList
{
    public static IReadOnlyList<RouteEntry> All { get; } = [];
}
