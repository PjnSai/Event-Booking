using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace EventBooking.EndToEndTests;

// Searching the wall with and without JavaScript, and by keyboard. Spec section 8 and docs/limits.md.
public class SearchBrowserTests(Chromium chromium)
{
    private static ILocator Box(IPage page) => page.Locator("input#q");

    private static ILocator Button(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Search" });

    private static ILocator Articles(IPage page) => page.Locator("#wall article");

    private static ILocator Count(IPage page) => page.Locator("#result-count");

    private static Regex Query(string word) => new($"[?&]q={word}(&|$)");

    [Fact]
    public async Task Without_JavaScript_the_wall_shows_and_the_form_searches_it()
    {
        using var app = RunningApp.Start(events: new ThreeEvents());
        var page = await chromium.NewPage(javaScript: false);

        await page.GotoAsync(app.Origin + "/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Poster wall");
        await Expect(Articles(page)).ToHaveCountAsync(3);
        await Expect(Count(page)).ToHaveTextAsync("3 events");

        await Box(page).FillAsync("jazz");
        await Button(page).ClickAsync();

        await Expect(page).ToHaveURLAsync(Query("jazz"));
        await Expect(Articles(page)).ToHaveCountAsync(1);
        await Expect(page.Locator("#wall h2")).ToHaveTextAsync("Jazz evening");
        await Expect(Count(page)).ToHaveTextAsync("1 event");
    }

    [Fact]
    public async Task Typing_filters_the_wall_without_loading_a_new_page()
    {
        using var app = RunningApp.Start(events: new ThreeEvents());
        var page = await chromium.NewPage();
        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await Expect(Articles(page)).ToHaveCountAsync(3);
        // A new page would lose this.
        await page.EvaluateAsync("() => { window.__samePage = true; }");

        await Box(page).PressSequentiallyAsync("jazz");

        await Expect(Articles(page)).ToHaveCountAsync(1);
        await Expect(page.Locator("#wall h2")).ToHaveTextAsync("Jazz evening");
        await Expect(Count(page)).ToHaveTextAsync("1 event");
        await Expect(page).ToHaveURLAsync(Query("jazz"));
        await Expect(Box(page)).ToBeFocusedAsync();
        await Expect(Box(page)).ToHaveValueAsync("jazz");

        await Box(page).FillAsync("zzzz");
        await Expect(Count(page)).ToHaveTextAsync("No events match. Try another day");
        await Expect(Articles(page)).ToHaveCountAsync(0);

        await Box(page).FillAsync("");
        await Expect(Count(page)).ToHaveTextAsync("3 events");
        await Expect(Articles(page)).ToHaveCountAsync(3);

        Assert.True(await page.EvaluateAsync<bool>("() => window.__samePage === true"), "A new page was loaded.");
    }

    [Fact]
    public async Task A_searcher_over_the_limit_is_told_to_slow_down()
    {
        using var app = RunningApp.Start(
            settings: new() { ["Limits:SearchesPerMinute"] = "1" }, events: new ThreeEvents());
        var page = await chromium.NewPage();
        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });

        // One change to the box sends one request: the first is allowed and the second isn't.
        await Box(page).FillAsync("jazz");
        await Expect(Articles(page)).ToHaveCountAsync(1);
        await Box(page).FillAsync("quiz");

        await Expect(Count(page)).ToHaveTextAsync("Slow down a little. Try again in a minute.");
    }

    // Someone typing a key every 0.7 seconds hasn't finished, so only the whole word is searched for.
    [Fact]
    public async Task Slow_typing_sends_one_search_a_second_after_the_last_key()
    {
        using var app = RunningApp.Start(events: new ThreeEvents());
        var page = await chromium.NewPage();
        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        var searches = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Request += (_, request) =>
        {
            if (request.Url.Contains("q=", StringComparison.Ordinal))
            {
                searches.Enqueue(new Uri(request.Url).Query);
            }
        };

        await Box(page).PressSequentiallyAsync("jazz", new() { Delay = 700 });
        await Expect(page).ToHaveURLAsync(Query("jazz"));
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        Assert.Equal(["?q=jazz"], searches);
    }

    // DESIGN.md: the focus outline is 4px with a gap.
    private static async Task AssertFocusedAndOutlined(ILocator element)
    {
        await Expect(element).ToBeFocusedAsync();
        var outline = await element.EvaluateAsync<string>(
            "e => { const s = getComputedStyle(e); return [s.outlineStyle, parseFloat(s.outlineWidth), " +
            "parseFloat(s.outlineOffset), s.outlineColor].join('|'); }");
        var parts = outline.Split('|');

        Assert.True(
            parts[0] != "none"
                && double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) >= 4
                && double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) > 0
                && !parts[3].EndsWith(", 0)", StringComparison.Ordinal)
                && parts[3] != "transparent",
            $"No visible 4px focus outline with a gap: style|width|offset|colour is {outline}.");
    }

    [Fact]
    public async Task The_search_box_and_button_work_from_the_keyboard_and_show_where_you_are()
    {
        using var app = RunningApp.Start(events: new ThreeEvents());
        var page = await chromium.NewPage();
        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await TabToBox(page);

        await AssertFocusedAndOutlined(Box(page));
        await page.Keyboard.TypeAsync("jazz");
        await page.Keyboard.PressAsync("Tab");
        await AssertFocusedAndOutlined(Button(page));

        // A navigation request can only be the form: htmx's own requests aren't navigations.
        await page.RunAndWaitForRequestAsync(
            () => page.Keyboard.PressAsync("Enter"),
            request => request.IsNavigationRequest && Query("jazz").IsMatch(request.Url));
        await Expect(Articles(page)).ToHaveCountAsync(1);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await TabToBox(page);
        await page.Keyboard.TypeAsync("quiz");
        await page.RunAndWaitForRequestAsync(
            () => page.Keyboard.PressAsync("Enter"),
            request => request.IsNavigationRequest && Query("quiz").IsMatch(request.Url));
        await Expect(page.Locator("#wall h2")).ToHaveTextAsync("Quiz night");
    }

    private static async Task TabToBox(IPage page)
    {
        await Expect(Box(page)).ToHaveCountAsync(1);
        for (var presses = 0; presses < 10; presses++)
        {
            await page.Keyboard.PressAsync("Tab");
            if (await Box(page).EvaluateAsync<bool>("e => e === document.activeElement"))
            {
                return;
            }
        }

        Assert.Fail("Ten presses of Tab did not reach the search box.");
    }
}
