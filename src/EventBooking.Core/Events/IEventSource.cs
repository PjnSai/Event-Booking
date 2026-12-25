namespace EventBooking.Core.Events;

public interface IEventSource
{
    Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken);
}
