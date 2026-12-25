using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using EventBooking.Core.Events;

namespace EventBooking.IntegrationTests;

// What a visitor puts in a request body must not change the page, hold a request open or show details.
// Real Kestrel throughout.
public class RequestBodyTests
{
    private const string Form = "application/x-www-form-urlencoded";
    private const string Utf7Form = Form + "; charset=utf-7";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static AppFactory Real(
        IEventSource? events = null,
        string environment = "Production",
        Dictionary<string, string>? settings = null)
    {
        var factory = new AppFactory { Events = events, EnvironmentName = environment, Settings = settings ?? [] };
        factory.UseKestrel(0);
        factory.StartServer();
        return factory;
    }

    private static ByteArrayContent Body(string contentType, string text = "q=zq7nothing")
    {
        var content = new ByteArrayContent(Encoding.ASCII.GetBytes(text));
        Assert.True(content.Headers.TryAddWithoutValidation("Content-Type", contentType));
        return content;
    }

    private static ListSource ThreeEvents() =>
        new(Events.Make(1, "Jazz evening"), Events.Make(2, "Quiz night"), Events.Make(3, "Chess club"));

    [Theory]
    [InlineData(Form, "q=zq7nothing")]
    [InlineData(Form + "; charset=utf-8", "q=zq7nothing")]
    [InlineData(
        "multipart/form-data; boundary=zq7",
        "--zq7\r\nContent-Disposition: form-data; name=\"q\"\r\n\r\nzq7nothing\r\n--zq7--\r\n")]
    public async Task The_body_of_a_GET_is_never_read_as_a_search(string contentType, string body)
    {
        var source = ThreeEvents();
        using var factory = Real(source);
        using var client = factory.CreateClient();

        using var response = await client.Request("/", content: Body(contentType, body));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Html();
        var searched = Assert.Single(source.Searches);
        Assert.True(string.IsNullOrEmpty(searched), $"The body was searched for: '{searched}'.");
        Assert.Equal("", page.QuerySelector("input#q")!.GetAttribute("value") ?? "");
        Assert.Equal(3, page.QuerySelectorAll("ul#wall > li > article").Length);
        Assert.Equal("3 events", page.QuerySelector("p#result-count")!.TextContent.Trim());
    }

    [Fact]
    public async Task The_body_of_a_HEAD_is_never_read_as_a_search()
    {
        var source = ThreeEvents();
        using var factory = Real(source);
        using var client = factory.CreateClient();

        using var response = await client.Request("/", method: HttpMethod.Head, content: Body(Form));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.All(source.Searches, search => Assert.True(string.IsNullOrEmpty(search), $"Searched for '{search}'."));
    }

    // With one search a minute, a body that counted as a search would get round the limit.
    [Fact]
    public async Task A_search_in_the_body_cannot_get_round_the_search_limit()
    {
        var source = ThreeEvents();
        using var factory = Real(source, settings: new() { ["Limits:SearchesPerMinute"] = "1" });
        using var client = factory.CreateClient();

        for (var number = 1; number <= 3; number++)
        {
            using var response = await client.Request("/", content: Body(Form, "q=jazz"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.All(source.Searches, search => Assert.True(string.IsNullOrEmpty(search), $"Searched for '{search}'."));
    }

    [Fact]
    public async Task The_address_alone_says_what_is_searched_for_when_a_body_is_sent_too()
    {
        var source = ThreeEvents();
        using var factory = Real(source);
        using var client = factory.CreateClient();

        using var response = await client.Request("/?q=jazz", content: Body(Form, "q=chess"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("jazz", Assert.Single(source.Searches));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task An_old_character_set_on_a_body_never_causes_a_crash(string environment)
    {
        using var factory = Real(environment: environment);
        using var client = factory.CreateClient();

        var cases = new (string Method, string Url, HttpStatusCode Status)[]
        {
            ("GET", "/", HttpStatusCode.OK),
            ("HEAD", "/", HttpStatusCode.OK),
            ("GET", "/zq7-nothing-here", HttpStatusCode.NotFound),
            ("GET", "/status/404", HttpStatusCode.NotFound),
            ("POST", "/", HttpStatusCode.MethodNotAllowed),
            ("POST", "/health", HttpStatusCode.MethodNotAllowed),
            ("POST", "/status/404", HttpStatusCode.MethodNotAllowed),
            ("POST", "/zq7-nothing-here", HttpStatusCode.NotFound),
        };

        var wrong = new List<string>();
        foreach (var (method, url, status) in cases)
        {
            using var response = await client.Request(url, method: new HttpMethod(method), content: Body(Utf7Form));
            if (response.StatusCode != status)
            {
                wrong.Add($"{method} {url} gave {(int)response.StatusCode}, expected {(int)status}");
                continue;
            }

            HeaderTests.AssertLockedDown(response, $"{method} {url}", environment == "Production");
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    // Sends the request line and headers, then a little of the body. "trickle" keeps sending one byte at a time.
    private static async Task<(string Reply, TimeSpan Took)> Send(
        Uri server, string request, bool trickle, TimeSpan wait)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync(server.Host, server.Port, Cancel);
        var stream = socket.GetStream();
        var clock = Stopwatch.StartNew();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), Cancel);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var feeding = trickle ? Feed(stream, stop.Token) : Task.CompletedTask;

        var reply = new StringBuilder();
        var buffer = new byte[4096];
        var took = wait;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        limit.CancelAfter(wait);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token)) > 0)
            {
                reply.Append(Encoding.UTF8.GetString(buffer, 0, read));
                if (took == wait && reply.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    took = clock.Elapsed;
                    await stop.CancelAsync();
                    // The status and headers are in. Give the rest of the page a moment.
                    limit.CancelAfter(TimeSpan.FromSeconds(2));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (OperationCanceledException) when (!Cancel.IsCancellationRequested)
        {
        }

        await stop.CancelAsync();
        await feeding;
        return (reply.ToString(), took);
    }

    private static async Task Feed(NetworkStream stream, CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Task.Delay(200, stop);
                await stream.WriteAsync("x"u8.ToArray(), stop);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException)
        {
        }
    }

    private static string Get(string path, params string[] headers) =>
        $"GET {path} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n" +
        string.Concat(headers.Select(header => header + "\r\n")) + "\r\n";

    // Status code and body of a reply, after checking it carries every security header.
    private static (int Status, string Body) AssertReply(string reply, string environment)
    {
        var end = reply.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        Assert.True(end > 0, "No reply arrived.");
        var lines = reply[..end].Split("\r\n");
        var headers = lines.Skip(1)
            .Select(line => line.Split(':', 2))
            .ToLookup(parts => parts[0], parts => parts[1].Trim(), StringComparer.OrdinalIgnoreCase);
        var status = int.Parse(lines[0].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);

        var expected = HeaderTests.Always.ToList();
        if (environment == "Production")
        {
            expected.Add(("Strict-Transport-Security", HeaderTests.Hsts));
        }

        foreach (var (name, value) in expected)
        {
            var found = string.Join(" | ", headers[name]);
            Assert.True(found == value, $"{status}: {name} is '{found}', expected '{value}'.");
        }

        Assert.False(headers.Contains("Server"), $"{status}: has a Server header.");
        Assert.False(headers.Contains("Set-Cookie"), $"{status}: sets a cookie.");
        return (status, reply[(end + 4)..]);
    }

    [Theory]
    [InlineData(Form)]
    [InlineData(null)]
    public async Task A_trickled_body_on_the_wall_gets_504_in_about_the_time_limit(string? contentType)
    {
        using var factory = Real(settings: new() { ["Limits:RequestTimeoutSeconds"] = "1" });
        using var client = factory.CreateClient();
        string[] headers = contentType is null
            ? ["Content-Length: 60000"]
            : ["Content-Length: 60000", "Content-Type: " + contentType];

        var (reply, took) = await Send(client.BaseAddress!, Get("/", headers) + "q=", true, TimeSpan.FromSeconds(8));

        Assert.True(reply.Length > 0, "No reply within 8 seconds, with a 1 second time limit.");
        Assert.StartsWith("HTTP/1.1 504", reply, StringComparison.Ordinal);
        Assert.True(took < TimeSpan.FromSeconds(4), $"The 504 took {took.TotalSeconds:F1} s with a 1 second limit.");
        AssertReply(reply, "Production");
    }

    [Theory]
    [InlineData("Production", "/health", "chunk")]
    [InlineData("Development", "/health", "chunk")]
    [InlineData("Production", "/", "chunk")]
    [InlineData("Production", "/health", "stall")]
    [InlineData("Development", "/health", "stall")]
    [InlineData("Production", "/", "stall")]
    public async Task A_broken_body_is_refused_without_details(string environment, string path, string fault)
    {
        using var factory = Real(environment: environment, settings: new() { ["Limits:RequestTimeoutSeconds"] = "1" });
        using var client = factory.CreateClient();
        // Start-up lines name the content folder, so only what is logged after this counts.
        var startUp = factory.Logs.Lines.Count;
        Assert.True(startUp > 0, "No log lines were captured, so checking them would prove nothing.");

        var request = fault == "chunk"
            ? Get(path, "Transfer-Encoding: chunked") + "zz\r\n"
            : Get(path, "Content-Length: 60000") + "abc";
        var (reply, _) = await Send(client.BaseAddress!, request, false, TimeSpan.FromSeconds(8));

        var (status, body) = AssertReply(reply, environment);
        Assert.True(status is (>= 400 and < 500) or 504, $"{path} with a broken body gave {status}.");
        AssertNoPaths(WebUtility.HtmlDecode(body), "The reply");
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);

        await Task.Delay(500, Cancel);
        foreach (var line in factory.Logs.Lines.Skip(startUp))
        {
            AssertNoPaths(line.Text, $"A {line.Category} log line");
        }
    }

    private static void AssertNoPaths(string text, string what)
    {
        var found = Regex.Match(text, @"[A-Za-z]:\\[^\r\n<]*|\.cs:line[^\r\n<]*|/(home|Users)/[^\s<]*");
        Assert.False(found.Success, $"{what} shows a local path: {found.Value}");
        Assert.DoesNotContain(AppContext.BaseDirectory, text, StringComparison.OrdinalIgnoreCase);
    }
}
