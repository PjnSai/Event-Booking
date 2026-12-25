using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace EventBooking.IntegrationTests;

// Errors show no details (A10). Logs hold no query strings or search text (T-23), and record refusals.
public class ErrorAndLogTests
{
    private const string Visitor = "203.0.113.77";

    private static List<string> OurLines(AppFactory factory, string containing) =>
        [.. factory.Logs.Lines
            .Where(line => line.Level >= LogLevel.Information)
            .Where(line => line.Text.Contains(containing, StringComparison.Ordinal))
            .Select(line => line.Text)];

    private static void AssertNoDetails(string html)
    {
        Assert.DoesNotContain(AppFactory.ThrownDetail, html, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", html, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", html, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs:line", html, StringComparison.Ordinal);
        Assert.DoesNotContain("AppFactory", html, StringComparison.Ordinal);
        Assert.DoesNotContain("zq7", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task A_crash_shows_a_reference_and_no_details(string environment)
    {
        using var factory = new AppFactory { EnvironmentName = environment };
        using var client = factory.CreateClient();

        using var response = await client.Request("/__test/throw?token=zq7query");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var html = await response.Text();
        var text = (await response.Html()).Body!.TextContent;
        Assert.Contains("Something went wrong", text, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"Reference:\s*[^\s<]{6,}"), text);
        AssertNoDetails(html);
    }

    [Theory]
    [InlineData("/zq7-nothing-here")]
    [InlineData("/zq7/deeper/path?token=zq7query")]
    [InlineData("/%3Cscript%3Ezq7%3C/script%3E")]
    public async Task A_missing_page_says_so_without_repeating_the_address(string url)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var html = await response.Text();
        Assert.Contains("Page not found", html, StringComparison.Ordinal);
        AssertNoDetails(html);
    }

    [Fact]
    public async Task Query_strings_and_search_text_are_never_logged()
    {
        using var factory = new AppFactory
        {
            Settings =
            {
                ["Limits:SearchesPerMinute"] = "1",
                ["Limits:RequestTimeoutSeconds"] = "1",
                ["Limits:RequestBodyBytes"] = "10",
            },
        };
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await client.Status("/?q=zq7search", Visitor));
        Assert.Equal(HttpStatusCode.TooManyRequests, await client.Status("/?q=zq7search", Visitor));
        using var tooBig = await client.Request(
            "/__test/read/zq-size?token=zq7query", method: HttpMethod.Post, content: new ByteArrayContent(new byte[11]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.GatewayTimeout, await client.Status("/__test/slow/zq-time?token=zq7query"));
        Assert.Equal(HttpStatusCode.InternalServerError, await client.Status("/__test/throw?token=zq7query"));
        Assert.Equal(HttpStatusCode.NotFound, await client.Status("/nothing?email=zq7query"));

        // Proof that logging was being captured, so an empty result below means something.
        Assert.NotEmpty(OurLines(factory, "/__test/read/zq-size"));
        Assert.NotEmpty(OurLines(factory, "/__test/slow/zq-time"));
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Text.Contains("zq7search", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Text.Contains("zq7query", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(Visitor, "203.0.113.77")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "cccc:dddd")]
    public async Task A_slowed_address_is_logged_once_a_minute_with_a_shortened_address(string address, string mustNotAppear)
    {
        using var factory = new AppFactory { Settings = { ["Limits:RequestsPerMinute"] = "1" } };
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, await client.Status("/zq-flood", address));
        for (var number = 0; number < 5; number++)
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, await client.Status("/zq-flood", address));
        }

        var line = Assert.Single(OurLines(factory, "/zq-flood"));
        Assert.DoesNotContain(mustNotAppear, line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(address.Contains(':') ? "2001:db8" : "203.0", line, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/__test/read/zq-size", true)]
    [InlineData("/__test/slow/zq-time", false)]
    public async Task Oversized_and_timed_out_requests_are_logged_with_a_shortened_address(string path, bool oversized)
    {
        using var factory = new AppFactory
        {
            Settings = { ["Limits:RequestTimeoutSeconds"] = "1", ["Limits:RequestBodyBytes"] = "10" },
        };
        using var client = factory.CreateClient();

        using var response = await client.Request(
            path,
            Visitor,
            oversized ? HttpMethod.Post : HttpMethod.Get,
            oversized ? new ByteArrayContent(new byte[11]) : null);

        Assert.Equal(oversized ? HttpStatusCode.RequestEntityTooLarge : HttpStatusCode.GatewayTimeout, response.StatusCode);
        var lines = OurLines(factory, path);
        Assert.NotEmpty(lines);
        Assert.Contains(lines, line => line.Contains("203.0", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Text.Contains(Visitor, StringComparison.Ordinal));
    }
}
