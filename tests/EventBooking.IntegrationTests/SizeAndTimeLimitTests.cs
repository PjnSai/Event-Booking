using System.Globalization;
using System.Net;

namespace EventBooking.IntegrationTests;

// docs/limits.md: request size 64 KB. Real Kestrel throughout.
public class SizeAndTimeLimitTests
{
    private const int Limit = 65_536;

    private static async Task<HttpResponseMessage> Send(HttpClient client, int bytes, bool chunked)
    {
        using var content = new ByteArrayContent(new byte[bytes]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/__test/read") { Content = content };
        request.Headers.TransferEncodingChunked = chunked;
        if (chunked)
        {
            content.Headers.ContentLength = null;
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_body_of_64_KB_passes_and_one_byte_more_gets_413(bool chunked)
    {
        using var factory = AppFactory.Kestrel();
        using var client = factory.CreateClient();

        using var atLimit = await Send(client, Limit, chunked);
        using var over = await Send(client, Limit + 1, chunked);

        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
        Assert.Equal(Limit.ToString(CultureInfo.InvariantCulture), await atLimit.Text());
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, over.StatusCode);
        if (!chunked)
        {
            Assert.Contains("That's too long", WebUtility.HtmlDecode(await over.Text()), StringComparison.Ordinal);
        }
    }

    // Only the headers are sent. Both sizes are below Kestrel's own default, so only the app's limit can answer.
    [Theory]
    [InlineData("65537")]
    [InlineData("20000000")]
    public async Task A_body_over_the_limit_is_refused_from_its_stated_length_before_it_arrives(string length)
    {
        using var factory = AppFactory.Kestrel();
        using var client = factory.CreateClient();

        var (reply, _) = await Http.Raw(
            client.BaseAddress!,
            $"POST /__test/read HTTP/1.1\r\nHost: localhost\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n",
            TimeSpan.FromSeconds(8));

        Assert.StartsWith("HTTP/1.1 413", reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_that_runs_too_long_gets_504()
    {
        using var factory = AppFactory.Kestrel(new() { ["Limits:RequestTimeoutSeconds"] = "1" });
        using var client = factory.CreateClient();

        using var quick = await client.Request("/health");
        using var slow = await client.Request("/__test/slow");

        Assert.Equal(HttpStatusCode.OK, quick.StatusCode);
        Assert.Equal(HttpStatusCode.GatewayTimeout, slow.StatusCode);
    }

    [Fact]
    public async Task A_connection_that_never_finishes_its_headers_is_closed()
    {
        using var factory = AppFactory.Kestrel(new() { ["Limits:RequestHeadersTimeoutSeconds"] = "1" });
        using var client = factory.CreateClient();

        var (finished, _) = await Http.Raw(
            client.BaseAddress!,
            "GET /health HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n",
            TimeSpan.FromSeconds(10));
        var (_, closed) = await Http.Raw(
            client.BaseAddress!,
            "GET /health HTTP/1.1\r\nHost: localhost\r\n",
            TimeSpan.FromSeconds(10));

        Assert.StartsWith("HTTP/1.1 200", finished, StringComparison.Ordinal);
        Assert.True(closed, "Still open after 10 seconds, with a 1 second limit on headers.");
    }
}
