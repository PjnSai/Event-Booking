using System.Collections.Concurrent;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace EventBooking.EndToEndTests;

// SPEC.md section 8, checked on the made-up events the app ships with.
public class WallQualityTests(Chromium chromium)
{
    private static async Task<IPage> OpenWall(Chromium chromium, RunningApp app, int width)
    {
        var page = await chromium.NewPage(width: width);
        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        // The design asks for at least 8 made-up events.
        await Expect(page.Locator("#wall article").Nth(7)).ToBeVisibleAsync();
        await page.EvaluateAsync("() => document.fonts.ready.then(() => true)");
        return page;
    }

    [Theory]
    [InlineData(320)]
    [InlineData(1280)]
    public async Task The_wall_has_no_WCAG_2_2_AA_violations(int width)
    {
        using var app = RunningApp.Start();
        var page = await OpenWall(chromium, app, width);

        var result = await page.RunAxe(new AxeRunOptions
        {
            RunOnly = new RunOnlyOptions
            {
                Type = "tag",
                Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"],
            },
        });

        var violations = result.Violations.Select(item =>
            $"{item.Id}: {item.Help} [{string.Join(", ", item.Nodes.Select(node => node.Target.ToString()))}]");
        Assert.True(result.Violations.Length == 0, string.Join(Environment.NewLine, violations));
        // target-size is the 2.2 rule, so this shows the 2.2 checks did run.
        Assert.Contains(
            "target-size",
            result.Passes.Concat(result.Incomplete).Concat(result.Inapplicable).Select(item => item.Id));
    }

    [Fact]
    public async Task At_320_px_nothing_needs_sideways_scrolling_and_the_search_is_easy_to_tap()
    {
        using var app = RunningApp.Start();
        var page = await OpenWall(chromium, app, 320);

        var scrollWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        Assert.True(scrollWidth <= 320, $"The page is {scrollWidth} px wide on a 320 px screen.");

        // Clipped overflow doesn't scroll, so check the content itself is on screen too.
        var outside = await page.EvaluateAsync<string[]>(
            "() => [...document.querySelectorAll('h1, h2, p, form, input, button, article, svg.poster')]" +
            ".filter(e => { const r = e.getBoundingClientRect(); return r.left < -0.5 || r.right > 320.5; })" +
            ".map(e => e.tagName + ' ' + e.textContent.trim().slice(0, 40))");
        Assert.Empty(outside);

        foreach (var selector in new[] { "input#q", "form#search-form button" })
        {
            var box = await page.Locator(selector).BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.True(box.Height >= 48, $"{selector} is {box.Height} px high.");
        }
    }

    [Fact]
    public async Task The_JavaScript_sent_for_the_wall_is_under_50_KB_compressed()
    {
        using var app = RunningApp.Start();
        var page = await chromium.NewPage();
        var scripts = new ConcurrentQueue<IRequest>();
        page.RequestFinished += (_, request) =>
        {
            if (request.ResourceType == "script")
            {
                scripts.Enqueue(request);
            }
        };

        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });

        var paths = scripts.Select(request => new Uri(request.Url).AbsolutePath).ToList();
        Assert.Contains("/js/htmx.min.js", paths);
        Assert.Contains("/js/site.js", paths);

        var sent = 0;
        foreach (var request in scripts)
        {
            var response = await request.ResponseAsync();
            Assert.True(response!.Status == 200, $"{request.Url} gave {response.Status}.");
            // The size on the wire, after compression.
            var size = (await request.SizesAsync()).ResponseBodySize;
            Assert.True(size > 0, $"{request.Url} reported no size.");
            sent += size;
        }

        Assert.True(sent < 50 * 1024, $"{sent} bytes of JavaScript sent.");
    }
}
