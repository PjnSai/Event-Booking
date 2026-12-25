namespace EventBooking.Core.Events;

// The made-up events, held in memory until there is a database.
public sealed class SampleEventSource(TimeProvider clock, WallLimits limits) : IEventSource
{
    public Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return Task.FromResult(WallQuery.Select(SampleEvents.Create(now), search, now, limits));
    }
}
