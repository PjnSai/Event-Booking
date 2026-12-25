using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using EventBooking.Core.Events;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace EventBooking.IntegrationTests;

// The product has no switch that turns a control off. Everything test-only is added from here.
internal sealed class AppFactory : WebApplicationFactory<Program>
{
    public const string AddressHeader = "X-Test-Address";
    public const string EndpointHeader = "X-Test-Endpoint";
    public const string ThrownDetail = "zq7-secret-detail";

    public string EnvironmentName { get; init; } = "Production";
    public Dictionary<string, string> Settings { get; init; } = [];
    public IEventSource? Events { get; init; }
    public TimeProvider? Clock { get; init; }
    public LogStore Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IStartupFilter, TestStartupFilter>();
            if (Events is not null)
            {
                services.Replace(ServiceDescriptor.Singleton(Events));
            }

            if (Clock is not null)
            {
                services.Replace(ServiceDescriptor.Singleton(Clock));
            }
        });
    }

    // A real Kestrel server on a free port, for size, time and server header tests.
    public static AppFactory Kestrel(Dictionary<string, string>? settings = null)
    {
        var factory = new AppFactory { Settings = settings ?? [] };
        factory.UseKestrel(0);
        factory.StartServer();
        return factory;
    }

    private sealed class TestStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // Before the app: choose the client address, and optionally pretend routing matched an endpoint.
            app.Use((context, rest) =>
            {
                if (context.Request.Headers.TryGetValue(AddressHeader, out var address))
                {
                    context.Connection.RemoteIpAddress = address == "none" ? null : IPAddress.Parse(address.ToString());
                }

                if (context.Request.Headers.TryGetValue(EndpointHeader, out var pattern))
                {
                    context.SetEndpoint(new RouteEndpoint(
                        http => http.Response.WriteAsync("reached"),
                        RoutePatternFactory.Parse(pattern.ToString()),
                        0,
                        EndpointMetadataCollection.Empty,
                        "test endpoint"));
                }

                return rest(context);
            });

            next(app);

            // After the app, so every control the app adds wraps these.
            app.Use(async (context, rest) =>
            {
                if (context.Request.Path.StartsWithSegments("/__test/read"))
                {
                    using var body = new MemoryStream();
                    await context.Request.Body.CopyToAsync(body, context.RequestAborted);
                    await context.Response.WriteAsync(body.Length.ToString(CultureInfo.InvariantCulture));
                }
                else if (context.Request.Path.StartsWithSegments("/__test/slow"))
                {
                    await Task.Delay(TimeSpan.FromSeconds(20), context.RequestAborted);
                    await context.Response.WriteAsync("slow done");
                }
                else if (context.Request.Path.StartsWithSegments("/__test/throw"))
                {
                    throw new InvalidOperationException(ThrownDetail);
                }
                else
                {
                    await rest(context);
                }
            });
        };
    }
}

internal static class Http
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static async Task<HttpResponseMessage> Request(
        this HttpClient client,
        string url,
        string? address = null,
        HttpMethod? method = null,
        HttpContent? content = null,
        params (string Name, string Value)[] headers)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, url) { Content = content };
        if (address is not null)
        {
            request.Headers.Add(AppFactory.AddressHeader, address);
        }

        foreach (var (name, value) in headers)
        {
            Assert.True(request.Headers.TryAddWithoutValidation(name, value));
        }

        return await client.SendAsync(request, Cancel);
    }

    public static async Task<HttpStatusCode> Status(this HttpClient client, string url, string? address = null)
    {
        using var response = await client.Request(url, address);
        return response.StatusCode;
    }

    public static Task<string> Text(this HttpResponseMessage response) => response.Content.ReadAsStringAsync(Cancel);

    public static async Task<IHtmlDocument> Html(this HttpResponseMessage response) =>
        await new HtmlParser().ParseDocumentAsync(await response.Text(), Cancel);

    public static async Task<IHtmlDocument> Page(this HttpClient client, string url)
    {
        using var response = await client.Request(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Html();
    }

    // Sends bytes exactly as written and returns everything until the server closes or the time runs out.
    public static async Task<(string Reply, bool Closed)> Raw(Uri server, string request, TimeSpan wait)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync(server.Host, server.Port, Cancel);
        var stream = socket.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), Cancel);

        var reply = new StringBuilder();
        var buffer = new byte[4096];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        limit.CancelAfter(wait);
        try
        {
            int read;
            while ((read = await stream.ReadAsync(buffer, limit.Token)) > 0)
            {
                reply.Append(Encoding.ASCII.GetString(buffer, 0, read));
            }

            return (reply.ToString(), true);
        }
        catch (IOException)
        {
            return (reply.ToString(), true);
        }
        catch (OperationCanceledException) when (!Cancel.IsCancellationRequested)
        {
            return (reply.ToString(), false);
        }
    }
}

internal sealed class StoppedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

// Returns the list as given, and remembers what was searched for.
internal sealed class ListSource(params EventSummary[] events) : IEventSource
{
    public ConcurrentQueue<string?> Searches { get; } = new();

    public Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken)
    {
        Searches.Enqueue(search);
        return Task.FromResult<IReadOnlyList<EventSummary>>(events);
    }
}

// Searches the list with the real wall rules.
internal sealed class SearchingSource(params EventSummary[] events) : IEventSource
{
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken) =>
        Task.FromResult(WallQuery.Select(events, search, Now, new WallLimits(20, 100)));
}

internal static class Events
{
    public static EventSummary Make(
        int id = 1,
        string title = "Quiz night",
        string? posterTitle = null,
        Category category = Category.Music,
        int capacity = 10,
        int booked = 2,
        string place = "Room 2",
        DateTimeOffset? startsAt = null) =>
        new(
            new Guid($"00000000-0000-0000-0000-{id:D12}"),
            title,
            posterTitle ?? title,
            category,
            startsAt ?? new DateTimeOffset(2026, 7, 15, 18, 0, 0, TimeSpan.Zero),
            place,
            capacity,
            booked);
}

internal sealed record LogLine(string Category, LogLevel Level, string Text);

internal sealed class LogStore : ILoggerProvider, ISupportExternalScope
{
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public ConcurrentQueue<LogLine> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    // Keeps the message, the exception, every named value and every scope, as a real log sink could.
    private static string Describe(object? state) =>
        state is IEnumerable<KeyValuePair<string, object?>> pairs
            ? string.Join(" ", pairs.Select(pair => $"{pair.Key}={pair.Value}")) + " " + state
            : state?.ToString() ?? "";

    private sealed class Logger(LogStore store, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => store._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var text = new StringBuilder(formatter(state, exception)).Append(' ').Append(Describe(state)).Append(' ').Append(exception);
            store._scopes.ForEachScope((scope, builder) => builder.Append(' ').Append(Describe(scope)), text);
            store.Lines.Enqueue(new LogLine(category, logLevel, text.ToString()));
        }
    }
}
