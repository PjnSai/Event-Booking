using System.Net;
using EventBooking.Web.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace EventBooking.IntegrationTests;

public class RouteTests
{
    private static readonly string[] Expected = ["/", "/health", "/status/{code:int?}"];

    private static List<string> RealPatterns(AppFactory factory) =>
        [.. factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(endpoint => endpoint is RouteEndpoint route
                ? "/" + route.RoutePattern.RawText!.TrimStart('/')
                : endpoint.DisplayName ?? "(unnamed endpoint)")
            .Distinct()
            .Order(StringComparer.Ordinal)];

    [Fact]
    public void The_route_list_is_exactly_the_three_public_pages()
    {
        Assert.Equal(Expected, RouteList.All.Select(entry => entry.Pattern).Order(StringComparer.Ordinal));
        Assert.All(RouteList.All, entry => Assert.Equal(Access.Anyone, entry.Access));
    }

    [Fact]
    public void Every_real_endpoint_is_on_the_list_and_every_listed_route_is_real()
    {
        using var factory = new AppFactory();

        var real = RealPatterns(factory);
        var listed = RouteList.All.Select(entry => entry.Pattern).ToList();

        Assert.Equal(Expected, real);
        Assert.Empty(real.Except(listed));
        Assert.Empty(listed.Except(real));
    }

    // The pretend endpoint is set before the app runs, as if routing had matched it.
    // The listed one proves the technique reaches an endpoint, so the refusals mean something.
    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task A_matched_endpoint_that_is_not_listed_is_refused(string method)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var listed = await client.Request("/health", headers: (AppFactory.EndpointHeader, "/health"));
        using var unlisted = await client.Request(
            "/zq7-unlisted", method: new HttpMethod(method), headers: (AppFactory.EndpointHeader, "/zq7-unlisted"));

        Assert.Equal("reached", await listed.Text());
        Assert.Equal(HttpStatusCode.NotFound, unlisted.StatusCode);
        Assert.DoesNotContain("reached", await unlisted.Text(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?q=jazz")]
    [InlineData("/health")]
    [InlineData("/status")]
    [InlineData("/status/500")]
    public async Task Any_method_but_GET_and_HEAD_gets_405(string url)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE", "OPTIONS", "TRACE" })
        {
            using var content = method is "TRACE" ? null : new FormUrlEncodedContent([new("q", "x")]);
            using var response = await client.Request(url, method: new HttpMethod(method), content: content);

            Assert.True(
                response.StatusCode == HttpStatusCode.MethodNotAllowed,
                $"{method} {url} gave {(int)response.StatusCode}, expected 405.");
        }
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/health")]
    public async Task GET_and_HEAD_are_allowed(string url)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var get = await client.Request(url);
        using var head = await client.Request(url, method: HttpMethod.Head);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
    }

    [Fact]
    public async Task Health_returns_plain_ok()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("ok", await response.Text());
    }

    [Theory]
    [InlineData("/status/400", 400, "Reference:")]
    [InlineData("/status/404", 404, "Page not found")]
    [InlineData("/status/500", 500, "Something went wrong")]
    [InlineData("/status/599", 599, null)]
    [InlineData("/status/200", 404, "Page not found")]
    [InlineData("/status/302", 404, "Page not found")]
    [InlineData("/status/399", 404, "Page not found")]
    [InlineData("/status/600", 404, "Page not found")]
    [InlineData("/status/-1", 404, "Page not found")]
    [InlineData("/status/99999999999", 404, "Page not found")]
    [InlineData("/status/abc", 404, "Page not found")]
    [InlineData("/status", 404, "Page not found")]
    public async Task The_status_page_only_answers_with_error_codes(string url, int code, string? text)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request(url);

        Assert.Equal(code, (int)response.StatusCode);
        var body = (await response.Html()).Body!.TextContent;
        Assert.False(string.IsNullOrWhiteSpace(body), "The error page is empty.");
        // The design gives wording for 404 and 500 only.
        if (text is not null && code is 404 or 500)
        {
            Assert.Contains(text, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_request_for_another_host_name_is_refused()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var ours = await client.Request("/health", headers: ("Host", "localhost"));
        using var theirs = await client.Request("/health", headers: ("Host", "zq7.invalid"));

        Assert.Equal(HttpStatusCode.OK, ours.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, theirs.StatusCode);
    }

    [Theory]
    [InlineData("/", "zq7.invalid")]
    [InlineData("/health", "localhost.zq7.invalid")]
    [InlineData("/zq7-nothing-here", "zq7.invalid:80")]
    public async Task A_refused_host_name_is_told_nothing(string url, string host)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request(url, headers: ("Host", host));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("", await response.Text());
    }
}
