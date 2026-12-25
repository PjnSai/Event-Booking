using System.Globalization;
using System.Net;
using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using EventBooking.Core.Events;

namespace EventBooking.IntegrationTests;

public class WallPageTests
{
    private static string Trimmed(IElement? element)
    {
        Assert.NotNull(element);
        return string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static async Task<IHtmlDocument> Wall(string url, params EventSummary[] events)
    {
        using var factory = new AppFactory { Events = new ListSource(events) };
        using var client = factory.CreateClient();
        return await client.Page(url);
    }

    private static IElement[] Articles(IHtmlDocument page) => [.. page.QuerySelectorAll("ul#wall > li > article")];

    private static double Number(IElement element, string name) =>
        double.Parse(element.GetAttribute(name) ?? "0", CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_page_has_its_heading_demo_note_and_search_form()
    {
        var page = await Wall("/", Events.Make());

        Assert.Equal("en-GB", page.DocumentElement.GetAttribute("lang"));
        Assert.Equal("Poster wall", Trimmed(Assert.Single(page.QuerySelectorAll("h1"))));
        Assert.Equal("Demo events. None of these are real.", Trimmed(page.QuerySelector("p.demo-note")));

        var form = page.QuerySelector("form#search-form[role=search]");
        Assert.NotNull(form);
        Assert.Equal("get", (form.GetAttribute("method") ?? "get").ToLowerInvariant());
        Assert.Equal("/", form.GetAttribute("action"));
        var input = form.QuerySelector("input#q[name=q]");
        Assert.NotNull(input);
        Assert.Equal("100", input.GetAttribute("maxlength"));
        Assert.Equal("Search events", Trimmed(page.QuerySelector("label[for=q]")));
        Assert.Equal("Search", Trimmed(form.QuerySelector("button")));
        Assert.NotNull(page.QuerySelector("p#result-count[role=status]"));
    }

    [Theory]
    [InlineData("/", 8, "8 events")]
    [InlineData("/?q=quiz", 8, "8 events")]
    [InlineData("/", 2, "2 events")]
    [InlineData("/", 1, "1 event")]
    [InlineData("/?q=quiz", 1, "1 event")]
    [InlineData("/?q=zebra", 0, "No events match. Try another day")]
    [InlineData("/", 0, "No events yet")]
    [InlineData("/?q=", 0, "No events yet")]
    public async Task The_result_count_is_worded_for_the_number_shown(string url, int shown, string wording)
    {
        var page = await Wall(url, [.. Enumerable.Range(1, shown).Select(n => Events.Make(n))]);

        Assert.Equal(wording, Trimmed(page.QuerySelector("p#result-count")));
        Assert.Equal(shown, Articles(page).Length);
    }

    [Fact]
    public async Task Each_event_is_a_labelled_article_in_the_order_given()
    {
        var page = await Wall(
            "/", Events.Make(3, "Third"), Events.Make(1, "First"), Events.Make(2, "Second"));

        var articles = Articles(page);
        Assert.Equal(
            ["00000000-0000-0000-0000-000000000003", "00000000-0000-0000-0000-000000000001", "00000000-0000-0000-0000-000000000002"],
            articles.Select(article => article.GetAttribute("data-event-id")));
        Assert.All(articles, article =>
        {
            var heading = article.QuerySelector("h2");
            Assert.NotNull(heading);
            Assert.False(string.IsNullOrEmpty(heading.Id));
            Assert.Equal(heading.Id, article.GetAttribute("aria-labelledby"));
        });
        Assert.Equal(3, articles.Select(article => article.GetAttribute("aria-labelledby")).Distinct().Count());
    }

    [Theory]
    [InlineData(Category.Music, "music", "#FFC21A", "#FFEFBD")]
    [InlineData(Category.SportAndOutdoors, "sport", "#FF7A5E", "#FFDDD5")]
    [InlineData(Category.SkillsAndWorkshops, "skills", "#7CC4FF", "#D9EEFF")]
    [InlineData(Category.TechAndScience, "tech", "#4FCF90", "#D3F5E3")]
    [InlineData(Category.FoodAndCommunity, "food", "#FF9FCB", "#FFE3F0")]
    [InlineData(Category.ArtsBooksAndFilm, "arts", "#B9A5FF", "#ECE6FF")]
    public async Task The_category_sets_the_code_and_the_two_colours(Category category, string code, string strong, string pale)
    {
        var page = await Wall("/", Events.Make(category: category));

        var article = Assert.Single(Articles(page));
        Assert.Equal(code, article.GetAttribute("data-category"));
        Assert.Equal(pale, article.QuerySelector("svg.poster rect.poster-paper")?.GetAttribute("fill"), ignoreCase: true);
        Assert.Equal(strong, article.QuerySelector("svg.poster rect.poster-ink")?.GetAttribute("fill"), ignoreCase: true);
    }

    // DESIGN.md: colour alone never says what kind of event it is.
    [Theory]
    [InlineData(Category.Music, "Music")]
    [InlineData(Category.SportAndOutdoors, "Sport and outdoors")]
    [InlineData(Category.SkillsAndWorkshops, "Skills and workshops")]
    [InlineData(Category.TechAndScience, "Tech and science")]
    [InlineData(Category.FoodAndCommunity, "Food and community")]
    [InlineData(Category.ArtsBooksAndFilm, "Arts, books and film")]
    public async Task Each_event_says_its_category_in_words(Category category, string words)
    {
        var page = await Wall("/", Events.Make(category: category));

        var article = Assert.Single(Articles(page));
        Assert.Equal(words, Trimmed(Assert.Single(article.QuerySelectorAll("p.poster-category"))));
    }

    // Every line of poster words is stretched to the same width inside the 300 wide poster.
    [Theory]
    [InlineData("Jazz", 1)]
    [InlineData("I", 1)]
    [InlineData("Big quiz night", 3)]
    [InlineData("Annual general meeting night", 3)]
    [InlineData("Supercalifragilisticexpialidocious", 1)]
    [InlineData("Caf\u00E9 \U0001F389", 2)]
    public async Task Every_poster_word_is_set_to_fill_the_width(string title, int lines)
    {
        var page = await Wall("/", Events.Make(title: title));

        var words = page.QuerySelectorAll("svg.poster .poster-word");
        Assert.Equal(lines, words.Length);
        Assert.All(words, word =>
        {
            Assert.Equal("268", word.GetAttribute("textLength"));
            Assert.Equal("spacingAndGlyphs", word.GetAttribute("lengthAdjust"));
        });
    }

    // The source gets text that is already clean, whatever it does with it.
    [Fact]
    public async Task Control_characters_are_removed_before_the_search_reaches_the_events()
    {
        var source = new ListSource(Events.Make());
        using var factory = new AppFactory { Events = source };
        using var client = factory.CreateClient();

        await client.Page("/?q=%07la%00te%09%0A%1B%20ja%7Fzz%C2%85");

        Assert.Equal("late jazz", Assert.Single(source.Searches));
    }

    [Fact]
    public async Task A_long_search_reaches_the_events_as_exactly_100_characters()
    {
        var source = new ListSource(Events.Make());
        using var factory = new AppFactory { Events = source };
        using var client = factory.CreateClient();

        // 50 a, a control character that doesn't count, then 100 b: the first 100 left are 50 of each.
        await client.Page("/?q=" + new string('a', 50) + "%00" + new string('b', 100));

        Assert.Equal(new string('a', 50) + new string('b', 50), Assert.Single(source.Searches));
    }

    [Fact]
    public async Task A_long_search_is_counted_in_characters_not_code_units()
    {
        var source = new ListSource(Events.Make());
        using var factory = new AppFactory { Events = source };
        using var client = factory.CreateClient();

        await client.Page("/?q=" + string.Concat(Enumerable.Repeat("%F0%9F%8E%89", 150)));

        Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F389", 100)), Assert.Single(source.Searches));
    }

    // AC-13: the poster is drawn from the event's own words and numbers, with no image.
    [Fact]
    public async Task Every_poster_is_drawn_from_its_events_own_title_with_no_image()
    {
        var page = await Wall(
            "/",
            Events.Make(1, "Annual General Meeting and Committee Elections", "AGM night"),
            Events.Make(2, "Big quiz night"),
            Events.Make(3, "Jazz"));

        var articles = Articles(page);
        string[][] expected = [["AGM", "NIGHT"], ["BIG", "QUIZ", "NIGHT"], ["JAZZ"]];
        Assert.Equal(expected.Length, articles.Length);
        for (var index = 0; index < expected.Length; index++)
        {
            var poster = Assert.Single(articles[index].QuerySelectorAll("svg.poster"));
            Assert.Equal("true", poster.GetAttribute("aria-hidden"));
            Assert.Equal(expected[index], poster.QuerySelectorAll("text.poster-word").Select(Trimmed));
        }

        var wall = page.QuerySelector("ul#wall")!;
        Assert.Empty(wall.QuerySelectorAll("img, image, picture, foreignObject, object, embed, use, a, [href], [src]"));
        Assert.DoesNotContain(
            wall.QuerySelectorAll("*").SelectMany(element => element.Attributes),
            attribute => attribute.Name.EndsWith("href", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(page.QuerySelectorAll("img"));
    }

    // Booked share of the poster's height, worked out by hand for each of the three heights.
    [Theory]
    [InlineData(10, 0, 0, 0, 0)]
    [InlineData(8, 5, 225, 262, 300)]
    [InlineData(3, 1, 120, 140, 160)]
    [InlineData(10, 10, 360, 420, 480)]
    [InlineData(10, 25, 360, 420, 480)]
    public async Task The_ink_rises_from_the_bottom_by_the_booked_share(int capacity, int booked, int at360, int at420, int at480)
    {
        var page = await Wall("/", [.. Enumerable.Range(1, 12).Select(n => Events.Make(n, capacity: capacity, booked: booked))]);

        Assert.Equal(12, Articles(page).Length);
        Assert.All(Articles(page), article =>
        {
            var poster = article.QuerySelector("svg.poster")!;
            var box = poster.GetAttribute("viewBox")!.Split(' ');
            Assert.Equal(["0", "0", "300"], box[..3]);
            var height = int.Parse(box[3], CultureInfo.InvariantCulture);
            var expected = height switch
            {
                360 => at360,
                420 => at420,
                480 => at480,
                _ => -1,
            };

            var ink = poster.QuerySelector("rect.poster-ink")!;
            Assert.Equal(expected, Number(ink, "height"));
            Assert.Equal(height, Number(ink, "y") + Number(ink, "height"));
        });
    }

    [Fact]
    public async Task Title_date_and_place_are_written_under_the_poster()
    {
        var start = new DateTimeOffset(2026, 7, 15, 18, 0, 0, TimeSpan.Zero);
        var page = await Wall("/", Events.Make(title: "Annual General Meeting", place: "Union, Room 4", startsAt: start));

        var article = Assert.Single(Articles(page));
        Assert.Equal("Annual General Meeting", Trimmed(article.QuerySelector("h2")));
        Assert.Equal("Union, Room 4", Trimmed(article.QuerySelector("p.poster-place")));
        var time = article.QuerySelector("p.poster-date > time");
        Assert.Equal("Wed 15 Jul, 19:00", Trimmed(time));
        Assert.Equal(start, DateTimeOffset.Parse(time!.GetAttribute("datetime")!, CultureInfo.InvariantCulture));
    }

    // AC-15: places left, or "Full", in text on every poster.
    [Fact]
    public async Task Every_poster_says_how_many_places_are_left()
    {
        var page = await Wall(
            "/",
            Events.Make(1, capacity: 10, booked: 2),
            Events.Make(2, capacity: 10, booked: 9),
            Events.Make(3, capacity: 10, booked: 10),
            Events.Make(4, capacity: 10, booked: 12),
            Events.Make(5, capacity: 100, booked: 0));

        var places = Articles(page).Select(article => article.QuerySelector("p.poster-places")).ToList();

        Assert.Equal(
            ["8 spaces left", "1 space left", "Full", "Full", "100 spaces left"],
            places.Select(Trimmed));
        Assert.Equal([false, false, true, true, false], places.Select(place => place!.ClassList.Contains("is-full")));
    }

    [Fact]
    public async Task The_search_box_text_is_passed_to_the_event_source()
    {
        var source = new ListSource(Events.Make());
        using var factory = new AppFactory { Events = source };
        using var client = factory.CreateClient();

        await client.Page("/?q=late%20jazz%20%25");

        Assert.Equal(["late jazz %"], source.Searches);
    }

    [Theory]
    [InlineData("/", 3)]
    [InlineData("/?q=%20%20", 3)]
    [InlineData("/?q=jazz", 1)]
    [InlineData("/?q=CAF%C3%89", 1)]
    [InlineData("/?q=zebra", 0)]
    [InlineData("/?q=%25", 0)]
    public async Task Searching_narrows_the_wall(string url, int shown)
    {
        using var factory = new AppFactory
        {
            Events = new SearchingSource(
                Events.Make(1, "Late jazz"), Events.Make(2, "Caf\u00E9 social"), Events.Make(3, "Five a side")),
        };
        using var client = factory.CreateClient();

        var page = await client.Page(url);

        Assert.Equal(shown, Articles(page).Length);
    }

    [Fact]
    public async Task The_wall_shows_no_more_than_20_events()
    {
        using var factory = new AppFactory
        {
            Events = new SearchingSource([.. Enumerable.Range(1, 500).Select(n => Events.Make(n))]),
        };
        using var client = factory.CreateClient();

        var page = await client.Page("/");

        Assert.Equal(20, Articles(page).Length);
        Assert.Equal("20 events", Trimmed(page.QuerySelector("p#result-count")));
    }

    [Fact]
    public async Task The_made_up_events_are_shown_when_nothing_replaces_them()
    {
        var clock = new StoppedClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
        using var factory = new AppFactory { Clock = clock };
        using var client = factory.CreateClient();

        var page = await client.Page("/");

        var articles = Articles(page);
        Assert.InRange(articles.Length, 8, 20);
        Assert.Equal($"{articles.Length} events", Trimmed(page.QuerySelector("p#result-count")));
        Assert.All(articles, article =>
        {
            Assert.NotEmpty(article.QuerySelectorAll("text.poster-word"));
            var places = Trimmed(article.QuerySelector("p.poster-places"));
            Assert.Matches(@"^(Full|1 space left|([2-9]|[1-9][0-9]+) spaces left)$", places);
        });
    }

    [Fact]
    public async Task The_page_size_setting_reaches_the_wall()
    {
        var clock = new StoppedClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
        using var factory = new AppFactory { Clock = clock, Settings = { ["Limits:ResultsPerPage"] = "3" } };
        using var client = factory.CreateClient();

        var page = await client.Page("/");

        Assert.Equal(3, Articles(page).Length);
    }

    // T-06: event text must stay text.
    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("\"><img src=x onerror=alert(1)>")]
    [InlineData("</text></svg><script>alert(1)</script>")]
    [InlineData("</h2></article><a href=//zq7.invalid>")]
    [InlineData("<svg onload=alert(1)>")]
    [InlineData("&lt;b&gt; @Model {{7*7}}")]
    public async Task A_hostile_title_is_shown_as_plain_text(string title)
    {
        var page = await Wall("/", Events.Make(title: title, place: title));

        var article = Assert.Single(Articles(page));
        Assert.Equal(title, article.QuerySelector("h2")!.TextContent.Trim());
        Assert.Equal(title, article.QuerySelector("p.poster-place")!.TextContent.Trim());
        AssertNothingInjected(page);
        // Every poster word is a piece of the title, still as text.
        Assert.All(article.QuerySelectorAll("text.poster-word"), word =>
        {
            Assert.Empty(word.Children);
            Assert.Contains(Trimmed(word), title.ToUpperInvariant(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Titles_with_broken_or_unusual_characters_do_not_break_the_page()
    {
        var page = await Wall(
            "/",
            Events.Make(1, "Jazz\uD800"),
            Events.Make(2, "Nul\u0000 and bell\u0007"),
            Events.Make(3, "\U0001F389 party \U0001F389"),
            Events.Make(4, new string('x', 80)),
            Events.Make(5, "   "));

        Assert.Equal(5, Articles(page).Length);
    }

    [Theory]
    [InlineData("%3Cscript%3Ealert(1)%3C%2Fscript%3E")]
    [InlineData("%22%3E%3Cimg%20src%3Dx%20onerror%3Dalert(1)%3E")]
    [InlineData("%27%20OR%201%3D1%3B%20DROP%20TABLE%20events%3B--")]
    [InlineData("%25%27%22%5C")]
    [InlineData("%00")]
    [InlineData("%ED%A0%80")]
    [InlineData("jazz&q=rock")]
    [InlineData("caf%C3%A9%20%F0%9F%8E%89")]
    public async Task A_hostile_search_is_harmless(string query)
    {
        using var factory = new AppFactory { Events = new SearchingSource(Events.Make()) };
        using var client = factory.CreateClient();

        using var response = await client.Request("/?q=" + query);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Text();
        Assert.DoesNotContain("<script>", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        var page = await response.Html();
        Assert.NotNull(page.QuerySelector("form#search-form input#q"));
        AssertNothingInjected(page);
    }

    [Fact]
    public async Task A_huge_search_is_cut_short()
    {
        var source = new ListSource(Events.Make());
        using var factory = new AppFactory { Events = source };
        using var client = factory.CreateClient();

        var page = await client.Page("/?q=" + new string('a', 5000));

        var echoed = page.QuerySelector("input#q")!.GetAttribute("value") ?? "";
        Assert.True(echoed.Length <= 100, $"The box holds {echoed.Length} characters.");
        Assert.All(source.Searches, search => Assert.Equal(new string('a', 100), SearchText.Clean(search, 100)));
    }

    [Fact]
    public async Task Htmx_is_wired_up_as_designed_with_its_risky_features_off()
    {
        var page = await Wall("/", Events.Make());

        var input = page.QuerySelector("input#q")!;
        (string Name, string Value)[] expected =
        [
            ("hx-get", "/"),
            ("hx-trigger", "input changed delay:1000ms"),
            ("hx-target", "#wall"),
            ("hx-select", "#wall"),
            ("hx-swap", "outerHTML"),
            ("hx-select-oob", "#result-count:innerHTML"),
            ("hx-push-url", "true"),
            ("hx-sync", "this:replace"),
        ];
        Assert.All(expected, item => Assert.Equal(item.Value, input.GetAttribute(item.Name)));

        using var config = JsonDocument.Parse(page.QuerySelector("meta[name=htmx-config]")!.GetAttribute("content")!);
        Assert.False(config.RootElement.GetProperty("allowEval").GetBoolean());
        Assert.False(config.RootElement.GetProperty("allowScriptTags").GetBoolean());
        Assert.True(config.RootElement.GetProperty("selfRequestsOnly").GetBoolean());
        Assert.False(config.RootElement.GetProperty("includeIndicatorStyles").GetBoolean());
        Assert.Equal(0, config.RootElement.GetProperty("historyCacheSize").GetInt32());

        var scripts = page.QuerySelectorAll("script").Select(script => script.GetAttribute("src")!.Split('?')[0]).ToList();
        Assert.Contains("/js/htmx.min.js", scripts);
        Assert.Contains("/js/site.js", scripts);
    }

    private static void AssertNothingInjected(IHtmlDocument page)
    {
        Assert.All(page.QuerySelectorAll("script"), script =>
            Assert.StartsWith("/js/", script.GetAttribute("src") ?? "(inline)", StringComparison.Ordinal));
        Assert.Empty(page.QuerySelectorAll("img, iframe, object, embed, ul#wall a, svg svg"));
        Assert.DoesNotContain(
            page.All.SelectMany(element => element.Attributes),
            attribute => attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }
}
