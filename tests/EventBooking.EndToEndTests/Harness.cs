using System.Collections.Concurrent;
using EventBooking.Core.Events;
using EventBooking.EndToEndTests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Chromium))]

namespace EventBooking.EndToEndTests;

// One browser for the whole run. Each test opens its own context, so nothing is shared between tests.
public sealed class Chromium : IAsyncLifetime
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async ValueTask InitializeAsync()
    {
        Assertions.SetDefaultExpectTimeout(10_000);
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync();
    }

    public async Task<IPage> NewPage(bool javaScript = true, int width = 1280)
    {
        var context = await _browser!.NewContextAsync(new()
        {
            JavaScriptEnabled = javaScript,
            ViewportSize = new() { Width = width, Height = 720 },
        });
        return await context.NewPageAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
    }
}

// The app on real Kestrel. The product has no switch that turns a control off: test-only parts are added here.
internal sealed class RunningApp : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string> _settings;
    private readonly IEventSource? _events;
    private readonly Action<IApplicationBuilder>? _around;

    private RunningApp(Dictionary<string, string> settings, IEventSource? events, Action<IApplicationBuilder>? around)
    {
        _settings = settings;
        _events = events;
        _around = around;
    }

    // Scheme, host and port, with no trailing slash.
    public string Origin { get; private set; } = "";

    // "around" adds middleware that wraps the whole app, so it sees each reply after every control has run.
    public static RunningApp Start(
        Dictionary<string, string>? settings = null,
        IEventSource? events = null,
        Action<IApplicationBuilder>? around = null)
    {
        var app = new RunningApp(settings ?? [], events, around);
        app.UseKestrel(0);
        app.StartServer();
        using var client = app.CreateClient();
        app.Origin = client.BaseAddress!.GetLeftPart(UriPartial.Authority);
        return app;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            if (_events is not null)
            {
                services.Replace(ServiceDescriptor.Singleton(_events));
            }

            if (_around is not null)
            {
                services.AddSingleton<IStartupFilter>(new Around(_around));
            }
        });
    }

    private sealed class Around(Action<IApplicationBuilder> around) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            around(app);
            next(app);
        };
    }
}

// Three events searched with the real wall rules, so every count below can be worked out by hand.
internal sealed class ThreeEvents : IEventSource
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly EventSummary[] All =
    [
        Make(1, "Jazz evening", Category.Music),
        Make(2, "Quiz night", Category.FoodAndCommunity),
        Make(3, "Chess club", Category.SkillsAndWorkshops),
    ];

    private static EventSummary Make(int id, string title, Category category) =>
        new(new Guid($"00000000-0000-0000-0000-{id:D12}"), title, title, category,
            Now.AddDays(id), "Room 2", 10, 2);

    public Task<IReadOnlyList<EventSummary>> GetWallAsync(string? search, CancellationToken cancellationToken) =>
        Task.FromResult(WallQuery.Select(All, search, Now, new WallLimits(20, 100)));
}

// Script errors, console errors and content security policy refusals seen by one page.
internal sealed class Problems
{
    // Added by the browser itself, so the page's policy doesn't apply to it.
    private const string Watch = """
        window.__refused = [];
        document.addEventListener('securitypolicyviolation',
            event => window.__refused.push(event.effectiveDirective + ' ' + event.blockedURI));
        """;

    public ConcurrentQueue<(string Text, string Location)> Errors { get; } = new();

    public static async Task<Problems> Watching(IPage page)
    {
        var problems = new Problems();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                problems.Errors.Enqueue((message.Text, message.Location));
            }
        };
        page.PageError += (_, error) => problems.Errors.Enqueue((error, ""));
        await page.AddInitScriptAsync(Watch);
        return problems;
    }

    public static Task<string[]> Refused(IPage page) => page.EvaluateAsync<string[]>("() => window.__refused");
}
