using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace EventBooking.EndToEndTests;

// AC-48, T-24 and AC-49 (clickjacking): another site can't frame any page, with either framing header alone.
public class FramingTests(Chromium chromium)
{
    // Another site's page. It frames whatever follows the #, and renames itself once the frame has finished loading.
    private const string OtherPage = """
        <!doctype html><title>waiting</title><iframe></iframe>
        <script>
        const frame = document.querySelector('iframe');
        frame.onload = () => { document.title = 'frame finished'; };
        frame.src = decodeURIComponent(location.hash.slice(1));
        </script>
        """;

    private static readonly (string Path, int Status, string Text)[] PageTypes =
    [
        ("/", 200, "Poster wall"),
        ("/status/404", 404, "Page not found"),
        ("/zq7-nothing-here", 404, "Page not found"),
        ("/health", 200, "ok"),
    ];

    private sealed record Sent(int Status, bool Csp, bool FrameOptions);

    private static async Task<WebApplication> OtherSite()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var site = builder.Build();
        site.Run(context =>
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            return context.Response.WriteAsync(OtherPage);
        });
        await site.StartAsync(TestContext.Current.CancellationToken);
        return site;
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    // The control: with both headers gone the page does load in the frame, so the other three rows can tell.
    [InlineData(true, true, true)]
    public async Task Another_site_can_frame_a_page_only_when_both_framing_headers_are_gone(
        bool removeCsp, bool removeFrameOptions, bool shown)
    {
        var sent = new ConcurrentDictionary<string, Sent>();
        using var app = RunningApp.Start(around: pipeline => pipeline.Use((context, next) =>
        {
            // Read on the way in: drawing an error page may change the request's path before the reply starts.
            var asked = context.Request.Path.Value!;

            // Registered before the app's own, so it runs after them and sees what really goes out.
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                if (removeCsp)
                {
                    headers.Remove("Content-Security-Policy");
                }

                if (removeFrameOptions)
                {
                    headers.Remove("X-Frame-Options");
                }

                sent[asked] = new Sent(
                    context.Response.StatusCode,
                    headers.ContainsKey("Content-Security-Policy"),
                    headers.ContainsKey("X-Frame-Options"));
                return Task.CompletedTask;
            });
            return next(context);
        }));
        await using var other = await OtherSite();

        // A different host name as well as a different port: another site, not just another origin.
        var appHost = new Uri(app.Origin).Host;
        var otherHost = appHost == "localhost" ? "127.0.0.1" : "localhost";
        var otherOrigin = $"http://{otherHost}:{new Uri(other.Urls.Single()).Port}";

        foreach (var (path, status, text) in PageTypes)
        {
            var page = await chromium.NewPage();
            await page.GotoAsync($"{otherOrigin}/#{Uri.EscapeDataString(app.Origin + path)}");
            await Expect(page).ToHaveTitleAsync("frame finished");

            Assert.True(sent.TryGetValue(path, out var reply), $"{path} was never asked for.");
            Assert.True(reply.Status == status, $"{path} gave {reply.Status}, expected {status}.");
            Assert.True(reply.Csp == !removeCsp, $"{path}: content security policy sent is {reply.Csp}.");
            Assert.True(
                reply.FrameOptions == !removeFrameOptions, $"{path}: X-Frame-Options sent is {reply.FrameOptions}.");

            var frame = page.Frames.Single(item => item != page.MainFrame);
            if (shown)
            {
                await Expect(frame.Locator("body")).ToContainTextAsync(text);
            }
            else
            {
                // Chromium puts its own error page in a frame it refuses.
                try
                {
                    await frame.WaitForURLAsync("chrome-error://**", new() { Timeout = 10_000 });
                }
                catch (TimeoutException)
                {
                    Assert.Fail($"{path} was shown inside another site's frame.");
                }
            }

            await page.Context.CloseAsync();
        }
    }
}
