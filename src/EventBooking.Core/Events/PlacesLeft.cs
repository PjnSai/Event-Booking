namespace EventBooking.Core.Events;

public static class PlacesLeft
{
    public static int Count(int capacity, int booked)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(booked);
        return Math.Max(capacity - booked, 0);
    }

    public static string Text(int capacity, int booked) => Count(capacity, booked) switch
    {
        0 => "Full",
        1 => "1 space left",
        var left => $"{left} spaces left",
    };
}
