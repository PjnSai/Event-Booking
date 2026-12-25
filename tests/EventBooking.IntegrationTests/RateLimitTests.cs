using System.Globalization;
using System.Net;

namespace EventBooking.IntegrationTests;

// AC-50 and T-25. Also the 30 a minute search limit from docs/limits.md.
public class RateLimitTests
{
    private const string Flooder = "203.0.113.7";
    private const string Other = "198.51.100.9";

    private static AppFactory Small(int requests = 3, int searches = 30) => new()
    {
        Settings =
        {
            ["Limits:RequestsPerMinute"] = requests.ToString(CultureInfo.InvariantCulture),
            ["Limits:SearchesPerMinute"] = searches.ToString(CultureInfo.InvariantCulture),
        },
    };

    private static async Task AssertSlowed(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Retry-After", out var values), "Retry-After is missing.");
        Assert.InRange(int.Parse(Assert.Single(values!), CultureInfo.InvariantCulture), 1, 60);
        Assert.Contains("Slow down a little", await response.Text(), StringComparison.Ordinal);
    }

    private static async Task Spend(HttpClient client, int times, string url, string? address)
    {
        for (var number = 1; number <= times; number++)
        {
            var status = await client.Status(url, address);
            Assert.True(status == HttpStatusCode.OK, $"Request {number} to {url} gave {(int)status}.");
        }
    }

    [Fact]
    public async Task The_301st_request_is_slowed_while_another_address_still_opens_the_wall()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        await Spend(client, 300, "/health", Flooder);

        using var refused = await client.Request("/", Flooder);
        await AssertSlowed(refused);
        using var neighbour = await client.Request("/", Other);
        Assert.Equal(HttpStatusCode.OK, neighbour.StatusCode);
    }

    [Fact]
    public async Task Requests_sent_at_the_same_moment_cannot_slip_past_the_limit()
    {
        using var factory = Small(requests: 50);
        using var client = factory.CreateClient();

        var statuses = await Task.WhenAll(Enumerable.Range(0, 80).Select(_ => client.Status("/health", Flooder)));

        Assert.Equal(50, statuses.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(30, statuses.Count(status => status == HttpStatusCode.TooManyRequests));
    }

    // T-20: nothing the visitor sends may choose the bucket.
    [Fact]
    public async Task Forwarding_headers_do_not_change_the_bucket()
    {
        using var factory = Small();
        using var client = factory.CreateClient();

        for (var number = 1; number <= 4; number++)
        {
            var fake = $"192.0.2.{number}";
            using var response = await client.Request(
                "/health",
                Flooder,
                headers: [("X-Forwarded-For", fake), ("X-Real-IP", fake), ("Forwarded", "for=" + fake)]);

            if (number <= 3)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
            else
            {
                await AssertSlowed(response);
            }
        }
    }

    [Theory]
    // Same /64: one bucket.
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2:ffff:ffff:ffff:ffff", true)]
    // An IPv4 address written the IPv6 way is the same visitor.
    [InlineData("203.0.113.7", "::ffff:203.0.113.7", true)]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:3::1", false)]
    [InlineData("::ffff:203.0.113.7", "::ffff:203.0.113.8", false)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    // Unknown addresses share one bucket.
    [InlineData("none", "none", true)]
    public async Task Addresses_share_a_bucket_only_when_they_are_the_same_visitor(string first, string second, bool shared)
    {
        using var factory = Small();
        using var client = factory.CreateClient();

        await Spend(client, 3, "/health", first);
        var status = await client.Status("/health", second);

        Assert.Equal(shared ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, status);
        Assert.Equal(HttpStatusCode.TooManyRequests, await client.Status("/health", first));
    }

    [Fact]
    public async Task The_31st_search_in_a_minute_is_slowed_but_the_wall_stays_open()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        await Spend(client, 30, "/?q=jazz", Flooder);

        using var refused = await client.Request("/?q=quiz", Flooder);
        await AssertSlowed(refused);
        Assert.Equal(HttpStatusCode.OK, await client.Status("/", Flooder));
        Assert.Equal(HttpStatusCode.OK, await client.Status("/?q=", Flooder));
        Assert.Equal(HttpStatusCode.OK, await client.Status("/?q=jazz", Other));
    }

    // The page reads "q" in any case, so the limit must too.
    [Fact]
    public async Task Writing_the_search_name_in_capitals_does_not_avoid_the_search_limit()
    {
        using var factory = Small(requests: 100, searches: 2);
        using var client = factory.CreateClient();

        await Spend(client, 1, "/?q=a", Flooder);
        await Spend(client, 1, "/?Q=b", Flooder);

        using var third = await client.Request("/?Q=c", Flooder);
        await AssertSlowed(third);
    }

    [Fact]
    public async Task Searches_also_count_towards_all_requests()
    {
        using var factory = Small();
        using var client = factory.CreateClient();

        await Spend(client, 3, "/?q=jazz", Flooder);

        using var refused = await client.Request("/health", Flooder);
        await AssertSlowed(refused);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?q=jazz")]
    [InlineData("/health")]
    public async Task The_slow_down_reply_is_a_small_page_with_a_way_back(string url)
    {
        using var factory = Small(requests: 1);
        using var client = factory.CreateClient();
        await Spend(client, 1, "/health", Flooder);

        using var refused = await client.Request(url, Flooder);

        await AssertSlowed(refused);
        Assert.Equal("text/html", refused.Content.Headers.ContentType?.MediaType);
        var html = await refused.Text();
        var page = await refused.Html();
        Assert.Equal("en-GB", page.DocumentElement.GetAttribute("lang"));
        Assert.False(string.IsNullOrWhiteSpace(page.Title), "The page has no title.");
        Assert.Contains("Slow down a little. Try again in a minute.", page.Body!.TextContent, StringComparison.Ordinal);
        Assert.NotNull(page.QuerySelector("a[href='/']"));
        Assert.Empty(page.QuerySelectorAll("style, [style], script:not([src])"));
        Assert.True(html.Length < 2048, $"The page is {html.Length} characters long.");
    }

    // Takes up to a minute: the window is fixed at 60 seconds and cannot be shortened.
    [Fact]
    public async Task A_slowed_address_is_let_back_in_after_the_time_it_was_told()
    {
        using var factory = Small(requests: 1);
        using var client = factory.CreateClient();
        await Spend(client, 1, "/health", Flooder);

        using var refused = await client.Request("/health", Flooder);
        await AssertSlowed(refused);
        var wait = int.Parse(refused.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
        await Task.Delay(TimeSpan.FromSeconds(wait + 2), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, await client.Status("/health", Flooder));
    }
}
