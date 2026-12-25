namespace EventBooking.Core.Events;

public sealed record EventSummary(
    Guid Id,
    string Title,
    string PosterTitle,
    Category Category,
    DateTimeOffset StartsAt,
    string Place,
    int Capacity,
    int BookedCount);
