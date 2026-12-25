using System.Net;

namespace EventBooking.IntegrationTests;

// AC-48 and T-24 (framing), T-06 (content security policy).
public class HeaderTests
{
    internal const string Hsts = "max-age=31536000; includeSubDomains";

    internal static readonly (string Name, string Value)[] Always =
    [
        ("Content-Security-Policy",
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; " +
            "connect-src 'self'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'"),
        ("X-Frame-Options", "DENY"),
        ("X-Content-Type-Options", "nosniff"),
        ("Referrer-Policy", "strict-origin-when-cross-origin"),
        ("Permissions-Policy", "camera=(), microphone=(), geolocation=(), payment=(), usb=()"),
        ("Cross-Origin-Opener-Policy", "same-origin"),
        ("Cross-Origin-Resource-Policy", "same-origin"),
    ];

    internal static void AssertLockedDown(HttpResponseMessage response, string label, bool production)
    {
        foreach (var (name, value) in Always)
        {
            AssertOne(response, label, name, value);
        }

        if (production)
        {
            AssertOne(response, label, "Strict-Transport-Security", Hsts);
        }
        else
        {
            Assert.False(response.Headers.Contains("Strict-Transport-Security"), $"{label}: HSTS outside Production.");
        }

        Assert.False(response.Headers.Contains("Set-Cookie"), $"{label}: sets a cookie.");
        Assert.False(response.Headers.Contains("Server"), $"{label}: has a Server header.");
    }

    private static void AssertOne(HttpResponseMessage response, string label, string name, string value)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values), $"{label}: {name} is missing.");
        var found = string.Join(" | ", values!);
        Assert.True(found == value, $"{label}: {name} is '{found}', expected '{value}'.");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Pages_files_and_missing_pages_carry_every_header(string environment)
    {
        using var factory = new AppFactory { EnvironmentName = environment };
        using var client = factory.CreateClient();
        var production = environment == "Production";

        var cases = new (string Method, string Url, HttpStatusCode Status)[]
        {
            ("GET", "/", HttpStatusCode.OK),
            ("GET", "/?q=jazz", HttpStatusCode.OK),
            ("GET", "/health", HttpStatusCode.OK),
            ("GET", "/js/htmx.min.js", HttpStatusCode.OK),
            ("GET", "/js/site.js", HttpStatusCode.OK),
            ("GET", "/fonts/Archivo-Regular.woff2", HttpStatusCode.OK),
            ("GET", "/zq7-nothing-here", HttpStatusCode.NotFound),
            ("GET", "/js/zq7-nothing.js", HttpStatusCode.NotFound),
            ("GET", "/status/404", HttpStatusCode.NotFound),
            ("POST", "/health", HttpStatusCode.MethodNotAllowed),
        };

        foreach (var (method, url, status) in cases)
        {
            using var response = await client.Request(url, method: new HttpMethod(method));

            Assert.True(response.StatusCode == status, $"{method} {url} gave {(int)response.StatusCode}.");
            AssertLockedDown(response, $"{method} {url}", production);
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Refused_and_failed_requests_carry_every_header(string environment)
    {
        using var factory = new AppFactory
        {
            EnvironmentName = environment,
            Settings =
            {
                ["Limits:RequestsPerMinute"] = "1",
                ["Limits:RequestTimeoutSeconds"] = "1",
                ["Limits:RequestBodyBytes"] = "10",
            },
        };
        using var client = factory.CreateClient();
        var production = environment == "Production";

        using var tooBig = await client.Request(
            "/__test/read", "203.0.113.1", HttpMethod.Post, new ByteArrayContent(new byte[11]));
        using var broken = await client.Request("/__test/throw", "203.0.113.2");
        using var slow = await client.Request("/__test/slow", "203.0.113.3");
        using var first = await client.Request("/health", "203.0.113.4");
        using var tooMany = await client.Request("/health", "203.0.113.4");

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode);
        Assert.Equal(HttpStatusCode.GatewayTimeout, slow.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, tooMany.StatusCode);
        AssertLockedDown(tooBig, "413", production);
        AssertLockedDown(broken, "500", production);
        AssertLockedDown(slow, "504", production);
        AssertLockedDown(tooMany, "429", production);
    }

    // TestServer never adds a Server header, so this needs the real server.
    [Fact]
    public async Task The_real_server_never_names_itself()
    {
        using var factory = AppFactory.Kestrel();
        using var client = factory.CreateClient();

        foreach (var url in new[] { "/", "/health", "/js/htmx.min.js", "/zq7-nothing-here", "/__test/throw" })
        {
            using var response = await client.Request(url);
            Assert.False(response.Headers.Contains("Server"), $"{url} has a Server header.");
        }

        // Kestrel answers a broken request itself, without running the app.
        var (reply, _) = await Http.Raw(client.BaseAddress!, "NONSENSE\r\n\r\n", TimeSpan.FromSeconds(10));

        Assert.StartsWith("HTTP/1.1 400", reply, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\nServer:", reply, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/", "Poster wall")]
    [InlineData("/zq7-nothing-here", "Page not found")]
    [InlineData("/__test/throw", "Something went wrong")]
    public async Task No_page_has_inline_script_or_style(string url, string expectedText)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request(url);
        var document = await response.Html();

        Assert.Contains(expectedText, document.Body!.TextContent, StringComparison.Ordinal);
        Assert.Empty(document.QuerySelectorAll("style"));
        Assert.Empty(document.QuerySelectorAll("[style]"));
        Assert.All(document.QuerySelectorAll("script"), script =>
        {
            Assert.StartsWith("/js/", script.GetAttribute("src") ?? "(inline)", StringComparison.Ordinal);
            Assert.Equal("", script.TextContent.Trim());
        });
        Assert.DoesNotContain(
            document.All.SelectMany(element => element.Attributes),
            attribute => attribute.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }
}
