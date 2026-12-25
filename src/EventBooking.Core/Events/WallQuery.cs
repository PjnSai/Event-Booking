namespace EventBooking.Core.Events;

public static class WallQuery
{
    public static IReadOnlyList<EventSummary> Select(
        IEnumerable<EventSummary> events,
        string? search,
        DateTimeOffset now,
        WallLimits limits) => throw new NotImplementedException();
}
