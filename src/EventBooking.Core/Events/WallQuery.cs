namespace EventBooking.Core.Events;

public static class WallQuery
{
    public static IReadOnlyList<EventSummary> Select(
        IEnumerable<EventSummary> events,
        string? search,
        DateTimeOffset now,
        WallLimits limits)
    {
        var wanted = SearchText.Clean(search, limits.SearchTextCharacters);

        // Every title contains "", so a blank search keeps everything.
        return
        [
            .. events
                .Where(item => item.StartsAt > now)
                .Where(item => item.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                    || item.PosterTitle.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.StartsAt)
                .ThenBy(item => item.Id)
                .Take(limits.ResultsPerPage),
        ];
    }
}
