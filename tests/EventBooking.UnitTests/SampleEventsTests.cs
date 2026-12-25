using System.Globalization;
using System.Text;
using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

public class SampleEventsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void There_are_at_least_8_covering_every_category()
    {
        var events = SampleEvents.Create(Now);

        Assert.True(events.Count >= 8, $"Only {events.Count} events.");
        Assert.Equal(Enum.GetValues<Category>(), events.Select(item => item.Category).Distinct().Order());
    }

    [Fact]
    public void They_include_the_awkward_cases()
    {
        var events = SampleEvents.Create(Now);

        Assert.Contains(events, item => item.BookedCount == item.Capacity);
        Assert.Contains(events, item => item.Capacity - item.BookedCount == 1);
        Assert.Contains(events, item => item.BookedCount == 0);
        Assert.Contains(events, item => item.Title.Normalize(NormalizationForm.FormD) != item.Title.Normalize(NormalizationForm.FormC));
        Assert.Contains(events, item => new StringInfo(item.PosterTitle).LengthInTextElements == 24);
    }

    [Theory]
    [InlineData("2026-12-25T10:00:00+00:00")]
    [InlineData("2026-12-31T23:59:59+00:00")]
    [InlineData("2027-03-28T00:59:00+00:00")]
    [InlineData("2031-07-01T12:00:00+00:00")]
    public void They_are_all_still_to_come_whenever_the_app_runs(string now)
    {
        var when = DateTimeOffset.Parse(now, CultureInfo.InvariantCulture);
        var events = SampleEvents.Create(when);

        Assert.NotEmpty(events);
        Assert.All(events, item => Assert.True(item.StartsAt > when, $"{item.Title} has passed."));
    }

    [Fact]
    public void Ids_are_fixed_and_unique()
    {
        var first = SampleEvents.Create(Now).Select(item => item.Id).Order().ToList();
        var later = SampleEvents.Create(Now.AddDays(40)).Select(item => item.Id).Order().ToList();

        Assert.NotEmpty(first);
        Assert.Equal(first, later);
        Assert.Equal(first.Count, first.Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, first);
    }

    [Fact]
    public void They_keep_within_the_spec_limits()
    {
        var events = SampleEvents.Create(Now);

        Assert.NotEmpty(events);
        Assert.All(events, item =>
        {
            Assert.InRange(item.Capacity, 1, 100);
            Assert.InRange(item.BookedCount, 0, item.Capacity);
            Assert.InRange(new StringInfo(item.Title).LengthInTextElements, 1, 80);
            Assert.InRange(new StringInfo(item.PosterTitle).LengthInTextElements, 1, 24);
            Assert.False(string.IsNullOrWhiteSpace(item.Place));
        });
    }
}
