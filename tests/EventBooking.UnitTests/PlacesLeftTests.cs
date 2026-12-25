using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

public class PlacesLeftTests
{
    [Theory]
    [InlineData(10, 2, 8, "8 spaces left")]
    [InlineData(100, 0, 100, "100 spaces left")]
    [InlineData(10, 8, 2, "2 spaces left")]
    [InlineData(10, 9, 1, "1 space left")]
    [InlineData(1, 0, 1, "1 space left")]
    [InlineData(10, 10, 0, "Full")]
    [InlineData(10, 12, 0, "Full")]
    [InlineData(1, int.MaxValue, 0, "Full")]
    [InlineData(int.MaxValue, 0, int.MaxValue, "2147483647 spaces left")]
    public void Count_and_text_follow_the_bookings(int capacity, int booked, int count, string text)
    {
        Assert.Equal(count, PlacesLeft.Count(capacity, booked));
        Assert.Equal(text, PlacesLeft.Text(capacity, booked));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(int.MinValue, 0)]
    [InlineData(10, -1)]
    [InlineData(10, int.MinValue)]
    public void Impossible_numbers_are_refused(int capacity, int booked)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlacesLeft.Count(capacity, booked));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlacesLeft.Text(capacity, booked));
    }
}
