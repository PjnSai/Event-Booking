using System.Globalization;
using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

public class UkTimeTests
{
    [Theory]
    // Winter: UK time is UTC. Summer: one hour ahead.
    [InlineData("2026-01-15T19:30:00+00:00", "Thu 15 Jan, 19:30")]
    [InlineData("2026-07-15T18:00:00+00:00", "Wed 15 Jul, 19:00")]
    [InlineData("2026-07-15T14:00:00-04:00", "Wed 15 Jul, 19:00")]
    [InlineData("2026-07-15T23:30:00+00:00", "Thu 16 Jul, 00:30")]
    [InlineData("2026-12-05T09:05:00+00:00", "Sat 5 Dec, 09:05")]
    // The clocks go forward at 01:00 UTC on 29 March 2026.
    [InlineData("2026-03-29T00:59:00+00:00", "Sun 29 Mar, 00:59")]
    [InlineData("2026-03-29T01:00:00+00:00", "Sun 29 Mar, 02:00")]
    public void Times_are_shown_as_UK_time(string instant, string expected) =>
        Assert.Equal(expected, UkTime.Display(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture)));

    [Fact]
    public void Words_do_not_depend_on_the_servers_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            Assert.Equal("Thu 15 Jan, 19:30", UkTime.Display(new DateTimeOffset(2026, 1, 15, 19, 30, 0, TimeSpan.Zero)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
