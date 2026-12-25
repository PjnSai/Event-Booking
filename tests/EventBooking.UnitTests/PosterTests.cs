using System.Security.Cryptography;
using System.Text;
using EventBooking.Core.Events;
using EventBooking.Core.Posters;

namespace EventBooking.UnitTests;

public class PosterTests
{
    // Height * booked / capacity, whole numbers only, worked out by hand for each of the three heights.
    [Theory]
    [InlineData(10, 0, 0, 0, 0)]
    [InlineData(10, 10, 360, 420, 480)]
    [InlineData(100, 150, 360, 420, 480)]
    [InlineData(3, 1, 120, 140, 160)]
    [InlineData(3, 2, 240, 280, 320)]
    [InlineData(7, 1, 51, 60, 68)]
    [InlineData(8, 5, 225, 262, 300)]
    [InlineData(100, 99, 356, 415, 475)]
    [InlineData(100_000_000, 50_000_000, 180, 210, 240)]
    public void Fill_matches_booked_over_capacity(int capacity, int booked, int at360, int at420, int at480)
    {
        for (var number = 0; number < 30; number++)
        {
            var drawing = Poster.Draw(Make.Event(capacity: capacity, booked: booked) with { Id = SpreadId(number) });

            var expected = drawing.Height switch
            {
                360 => at360,
                420 => at420,
                480 => at480,
                _ => throw new Xunit.Sdk.XunitException($"Height {drawing.Height} is not 360, 420 or 480."),
            };
            Assert.Equal(expected, drawing.FillHeight);
        }
    }

    [Fact]
    public void Width_is_300_and_the_height_comes_from_the_id_alone()
    {
        var heights = new HashSet<int>();
        for (var number = 0; number < 100; number++)
        {
            var item = Make.Event() with { Id = SpreadId(number) };
            var first = Poster.Draw(item);
            var later = Poster.Draw(item with
            {
                Title = "Changed",
                PosterTitle = "Changed",
                Category = Category.TechAndScience,
                BookedCount = 7,
                Capacity = 90,
                StartsAt = Make.Now.AddDays(40),
                Place = "Hall",
            });

            Assert.Equal(300, first.Width);
            Assert.Equal(first.Height, later.Height);
            heights.Add(first.Height);
        }

        Assert.Equal([360, 420, 480], heights.Order());
    }

    // The six inks come from the table in DESIGN.md.
    [Theory]
    [InlineData(Category.Music, "marigold", "#FFC21A", "#FFEFBD")]
    [InlineData(Category.SportAndOutdoors, "tomato", "#FF7A5E", "#FFDDD5")]
    [InlineData(Category.SkillsAndWorkshops, "sky", "#7CC4FF", "#D9EEFF")]
    [InlineData(Category.TechAndScience, "mint", "#4FCF90", "#D3F5E3")]
    [InlineData(Category.FoodAndCommunity, "pink", "#FF9FCB", "#FFE3F0")]
    [InlineData(Category.ArtsBooksAndFilm, "violet", "#B9A5FF", "#ECE6FF")]
    public void Each_category_has_its_ink(Category category, string name, string strong, string pale) =>
        Assert.Equal(new Ink(name, strong, pale), Poster.Draw(Make.Event(category: category)).Ink);

    [Fact]
    public void Words_come_from_the_events_poster_title()
    {
        var drawing = Poster.Draw(Make.Event(title: "Annual General Meeting", posterTitle: "AGM night"));

        Assert.Equal(["AGM", "NIGHT"], drawing.Lines);
    }

    [Fact]
    public void Drawing_the_same_event_twice_gives_the_same_poster()
    {
        var item = Make.Event(title: "Big quiz night", booked: 4);
        var first = Poster.Draw(item);
        var second = Poster.Draw(item);

        Assert.Equal(first.Lines, second.Lines);
        Assert.Equal((first.Ink, first.Width, first.Height, first.FillHeight),
            (second.Ink, second.Width, second.Height, second.FillHeight));
    }

    private static Guid SpreadId(int number) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"poster {number}")).AsSpan(0, 16));
}
