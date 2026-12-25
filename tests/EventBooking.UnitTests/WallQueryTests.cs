using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

public class WallQueryTests
{
    private static readonly WallLimits Limits = new(20, 100);

    private static List<Guid> Ids(IEnumerable<EventSummary> events, string? search = null, WallLimits? limits = null) =>
        [.. WallQuery.Select(events, search, Make.Now, limits ?? Limits).Select(item => item.Id)];

    [Fact]
    public void Nothing_in_gives_nothing_out() => Assert.Empty(Ids([]));

    [Fact]
    public void Only_events_that_start_after_now_are_shown()
    {
        EventSummary[] events =
        [
            Make.Event(1, Make.Now.AddDays(-1)),
            Make.Event(2, Make.Now.AddSeconds(-1)),
            Make.Event(3, Make.Now),
            Make.Event(4, Make.Now.AddSeconds(1)),
            // 12:30 on a clock one hour ahead is 11:30 UTC, which has passed.
            Make.Event(5, new DateTimeOffset(2026, 6, 1, 12, 30, 0, TimeSpan.FromHours(1))),
        ];

        Assert.Equal([Make.Id(4)], Ids(events));
    }

    [Fact]
    public void Soonest_comes_first_and_the_id_breaks_a_tie()
    {
        EventSummary[] events =
        [
            Make.Event(1, Make.Now.AddDays(3)),
            Make.Event(3, Make.Now.AddDays(2)),
            Make.Event(2, Make.Now.AddDays(2)),
            Make.Event(4, Make.Now.AddDays(1)),
        ];

        Assert.Equal([Make.Id(4), Make.Id(2), Make.Id(3), Make.Id(1)], Ids(events));
    }

    [Fact]
    public void No_more_than_20_of_the_soonest_are_returned()
    {
        // Event 1000 starts soonest, event 1 latest.
        var events = Enumerable.Range(1, 1000).Select(n => Make.Event(n, Make.Now.AddHours(1001 - n)));

        var expected = Enumerable.Range(0, 20).Select(n => Make.Id(1000 - n));

        Assert.Equal(expected, Ids(events));
    }

    [Fact]
    public void The_page_size_comes_from_the_limits()
    {
        var events = Enumerable.Range(1, 5).Select(n => Make.Event(n, Make.Now.AddHours(n)));

        Assert.Equal([Make.Id(1), Make.Id(2)], Ids(events, limits: new WallLimits(2, 100)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\u0000")]
    public void A_blank_search_shows_everything(string? search) =>
        Assert.Equal([Make.Id(1)], Ids([Make.Event(1)], search));

    [Theory]
    [InlineData("jazz", 1)]
    [InlineData("JAZZ", 1)]
    [InlineData("  jAz  ", 1)]
    [InlineData("caf\u00E9", 2)]
    [InlineData("CAF\u00C9", 2)]
    // "AGM" is only in the poster title.
    [InlineData("agm", 3)]
    // "committee" is only in the full title.
    [InlineData("committee", 3)]
    public void Search_matches_part_of_either_title_in_any_case(string search, int found)
    {
        EventSummary[] events =
        [
            Make.Event(1, title: "Late jazz session", posterTitle: "Late set"),
            Make.Event(2, title: "Caf\u00E9 society social"),
            Make.Event(3, title: "Annual committee elections", posterTitle: "AGM night"),
        ];

        Assert.Equal([Make.Id(found)], Ids(events, search));
    }

    [Theory]
    [InlineData("%", 2)]
    [InlineData("_", 3)]
    [InlineData(".*", 4)]
    [InlineData("[a-z]", 5)]
    public void Search_characters_are_taken_literally(string search, int found)
    {
        EventSummary[] events =
        [
            Make.Event(1, title: "Plain title"),
            Make.Event(2, title: "100% vinyl"),
            Make.Event(3, title: "snake_case club"),
            Make.Event(4, title: "Star .* night"),
            Make.Event(5, title: "Regex [a-z] workshop"),
        ];

        Assert.Equal([Make.Id(found)], Ids(events, search));
    }

    [Fact]
    public void No_match_gives_nothing() => Assert.Empty(Ids([Make.Event(1)], "zebra"));

    [Fact]
    public void Search_happens_before_the_page_is_cut()
    {
        var events = Enumerable.Range(1, 30)
            .Select(n => Make.Event(n, Make.Now.AddHours(n), n == 30 ? "Zebra talk" : "Quiz"));

        Assert.Equal([Make.Id(30)], Ids(events, "zebra"));
    }

    [Fact]
    public void Search_is_cut_to_the_length_limit_before_matching()
    {
        Assert.Equal([Make.Id(1)], Ids([Make.Event(1, title: "abc night")], "abcdef", new WallLimits(20, 3)));
    }

    [Fact]
    public async Task The_sample_source_reads_the_clock_and_the_limits()
    {
        var source = new SampleEventSource(new StoppedClock(Make.Now), new WallLimits(3, 100));

        var shown = await source.GetWallAsync(null, TestContext.Current.CancellationToken);
        var none = await source.GetWallAsync("zq7 no such event", TestContext.Current.CancellationToken);

        Assert.Equal(3, shown.Count);
        Assert.All(shown, item => Assert.True(item.StartsAt > Make.Now));
        Assert.Equal(shown.OrderBy(item => item.StartsAt).ThenBy(item => item.Id), shown);
        Assert.Empty(none);
    }

    private sealed class StoppedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
