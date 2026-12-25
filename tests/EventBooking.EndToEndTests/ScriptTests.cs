using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace EventBooking.EndToEndTests;

// T-06 and AC-49 (cross-site scripting): the content security policy.
public class ScriptTests(Chromium chromium)
{
    // What an attacker would get onto a page if Razor's escaping ever failed.
    private const string Injected =
        "<script>window.__inline = true;</script>" +
        "<img id=\"zq7-image\" alt=\"\" src=\"/zq7-missing.png\" onerror=\"window.__handler = true;\">";

    private static void InjectIntoPages(IApplicationBuilder pipeline, bool removeCsp) =>
        pipeline.Use(async (context, next) =>
        {
            context.Request.Headers.Remove("Accept-Encoding");
            if (removeCsp)
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.Remove("Content-Security-Policy");
                    return Task.CompletedTask;
                });
            }

            var real = context.Response.Body;
            using var held = new MemoryStream();
            context.Response.Body = held;
            await next(context);
            context.Response.Body = real;

            var reply = held.ToArray();
            if (context.Response.ContentType?.StartsWith("text/html", StringComparison.Ordinal) == true)
            {
                var html = Encoding.UTF8.GetString(reply)
                    .Replace("</body>", Injected + "</body>", StringComparison.Ordinal);
                reply = Encoding.UTF8.GetBytes(html);
                context.Response.ContentLength = reply.Length;
            }

            if (reply.Length > 0)
            {
                await real.WriteAsync(reply, context.RequestAborted);
            }
        });

    [Theory]
    [InlineData("/", 200, false)]
    [InlineData("/status/404", 404, false)]
    // The controls: without the policy the same two scripts do run, so the rows above can tell.
    [InlineData("/", 200, true)]
    [InlineData("/status/404", 404, true)]
    public async Task Injected_scripts_run_only_when_the_policy_is_gone(string path, int status, bool removeCsp)
    {
        using var app = RunningApp.Start(around: pipeline => InjectIntoPages(pipeline, removeCsp));
        var page = await chromium.NewPage();
        await Problems.Watching(page);
        // The image is missing, so its error event is where the onerror attribute would run.
        await page.AddInitScriptAsync("""
            document.addEventListener('error', event => {
                if (event.target.id === 'zq7-image') document.documentElement.dataset.imageFailed = 'yes';
            }, true);
            """);

        var response = await page.GotoAsync(app.Origin + path);

        Assert.Equal(status, response!.Status);
        await Expect(page.Locator("#zq7-image")).ToHaveCountAsync(1);
        await Expect(page.Locator("html[data-image-failed]")).ToHaveCountAsync(1);
        Assert.Equal(removeCsp, await page.EvaluateAsync<bool>("() => window.__inline === true"));
        Assert.Equal(removeCsp, await page.EvaluateAsync<bool>("() => window.__handler === true"));

        var refused = await Problems.Refused(page);
        if (removeCsp)
        {
            Assert.Empty(refused);
        }
        else
        {
            Assert.Contains(refused, item => item.StartsWith("script-src-elem", StringComparison.Ordinal));
            Assert.Contains(refused, item => item.StartsWith("script-src-attr", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task The_wall_loads_and_filters_with_nothing_refused_and_no_console_errors()
    {
        using var app = RunningApp.Start(events: new ThreeEvents());
        var page = await chromium.NewPage();
        var problems = await Problems.Watching(page);

        await page.GotoAsync(app.Origin + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await Expect(page.Locator("#wall article")).ToHaveCountAsync(3);
        // Our own script and style did load, so the policy isn't passing by blocking everything.
        Assert.True(await page.EvaluateAsync<bool>("() => typeof window.htmx === 'object'"), "htmx did not run.");
        Assert.True(
            await page.EvaluateAsync<bool>(
                "() => document.styleSheets.length > 0 && [...document.styleSheets].every(s => s.cssRules.length > 0)"),
            "The style sheet was not applied.");

        await page.Locator("input#q").PressSequentiallyAsync("jazz");
        await Expect(page.Locator("#wall article")).ToHaveCountAsync(1);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        Assert.Empty(await Problems.Refused(page));
        Assert.Empty(problems.Errors);
    }

    [Theory]
    [InlineData("/status/404", 404, "Page not found")]
    [InlineData("/zq7-nothing-here", 404, "Page not found")]
    [InlineData("/status/500", 500, "Something went wrong")]
    public async Task The_error_page_has_nothing_refused_and_no_console_errors(string path, int status, string text)
    {
        using var app = RunningApp.Start();
        var page = await chromium.NewPage();
        var problems = await Problems.Watching(page);
        var url = app.Origin + path;

        var response = await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.NetworkIdle });

        Assert.Equal(status, response!.Status);
        await Expect(page.Locator("body")).ToContainTextAsync(text);
        Assert.Empty(await Problems.Refused(page));
        // Chromium always logs the page's own error status. Anything else counts.
        Assert.DoesNotContain(
            problems.Errors,
            error => !(error.Text.StartsWith("Failed to load resource", StringComparison.Ordinal)
                && error.Location.StartsWith(url + ":", StringComparison.Ordinal)));
    }
}
