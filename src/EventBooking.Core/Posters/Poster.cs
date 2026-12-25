using EventBooking.Core.Events;

namespace EventBooking.Core.Posters;

public static class Poster
{
    private const int Width = 300;
    private static readonly int[] Heights = [360, 420, 480];

    public static PosterDrawing Draw(EventSummary item)
    {
        // Worked out from the id, so a poster keeps its shape on every visit and every server.
        var height = Heights[item.Id.ToByteArray().Sum(part => part) % Heights.Length];

        // long, because height times a large booking count doesn't fit in an int.
        var fill = (int)((long)height * Math.Min(item.BookedCount, item.Capacity) / item.Capacity);

        return new(PosterTitle.Lines(item.PosterTitle), InkFor(item.Category), Width, height, fill);
    }

    private static Ink InkFor(Category category) => category switch
    {
        Category.Music => new("marigold", "#FFC21A", "#FFEFBD"),
        Category.SportAndOutdoors => new("tomato", "#FF7A5E", "#FFDDD5"),
        Category.SkillsAndWorkshops => new("sky", "#7CC4FF", "#D9EEFF"),
        Category.TechAndScience => new("mint", "#4FCF90", "#D3F5E3"),
        Category.FoodAndCommunity => new("pink", "#FF9FCB", "#FFE3F0"),
        Category.ArtsBooksAndFilm => new("violet", "#B9A5FF", "#ECE6FF"),
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };
}
