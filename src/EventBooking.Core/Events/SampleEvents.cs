namespace EventBooking.Core.Events;

// Demo events. Every society, place and person here is invented.
public static class SampleEvents
{
    public static IReadOnlyList<EventSummary> Create(DateTimeOffset now)
    {
        EventSummary Make(
            int number,
            string title,
            string posterTitle,
            Category category,
            int daysAhead,
            int hour,
            string place,
            int capacity,
            int booked) =>
            new(
                new Guid($"5a1e0000-0000-4000-8000-{number:D12}"),
                title,
                posterTitle,
                category,
                UkTime.DaysAfter(now, daysAhead, hour, 0),
                place,
                capacity,
                booked);

        return
        [
            Make(1, "Late jazz with the Moonpenny Trio", "Late jazz", Category.Music,
                1, 20, "Quillon Hall", 60, 42),
            Make(2, "Sunrise walk with the Bramblewick Ramblers", "Sunrise walk", Category.SportAndOutdoors,
                2, 7, "Gate 2, Tamsin Park", 30, 29),
            Make(3, "Sew your own tote bag with Odile Fenwright", "Tote bag workshop", Category.SkillsAndWorkshops,
                3, 14, "Room 12, Larkspur Building", 16, 16),
            Make(4, "Build a tiny weather station with the Cobweb Circuit Club", "Tiny weather station", Category.TechAndScience,
                4, 18, "Lab 3, Quillon Hall", 24, 0),
            Make(5, "Crème brûlée night with the Pudding Society", "Crème brûlée night", Category.FoodAndCommunity,
                5, 19, "The Copper Kettle Kitchen", 20, 11),
            Make(6, "Open mic for poets and storytellers", "Poets and storytime club", Category.ArtsBooksAndFilm,
                6, 19, "Inkwell Room, Tamsin Court", 45, 23),
            Make(7, "Seed swap and soup", "Seed swap", Category.FoodAndCommunity,
                8, 12, "Thistledown Allotments", 40, 17),
            Make(8, "Ukulele jam for complete beginners", "Ukulele jam", Category.Music,
                9, 17, "Pennywhistle Rooms", 25, 5),
            Make(9, "Five a side kickabout", "Five a side", Category.SportAndOutdoors,
                11, 16, "Dandelion Lane Pitch", 10, 8),
            Make(10, "Retro game evening with the Pixel Parlour", "Retro games", Category.TechAndScience,
                13, 18, "Room 5, Larkspur Building", 32, 14),
            Make(11, "Short films by the Paper Lantern Film Club", "Short films", Category.ArtsBooksAndFilm,
                16, 19, "The Little Screen, Quillon Hall", 50, 33),
        ];
    }
}
