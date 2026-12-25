namespace EventBooking.Core.Events;

public sealed class SampleEventSource(TimeProvider clock, WallLimits limits) : IEventSource
{
    // Held in fields only so the unread-parameter warning doesn't fail the skeleton build.
    private readonly TimeProvider _clock = clock;
    private readonly WallLimits _limits = limits;

    public Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
