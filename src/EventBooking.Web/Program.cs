using EventBooking.Core.Events;
using EventBooking.Web.Routing;
using EventBooking.Web.Security;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Http.Timeouts;

var builder = WebApplication.CreateBuilder(args);

// Checked before any setting is used.
var problems = StartupChecks.Find(builder.Configuration, builder.Environment);
if (problems.Count > 0)
{
    throw new InvalidOperationException(string.Join(Environment.NewLine, problems));
}

int Limit(string name) => builder.Configuration.GetValue<int>($"Limits:{name}");

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    // Kestrel counts the framing of a chunked body too, so this is the outer guard and BodyLimit is exact.
    kestrel.Limits.MaxRequestBodySize = 2L * Limit("RequestBodyBytes");
    kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(Limit("RequestHeadersTimeoutSeconds"));
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new WallLimits(Limit("ResultsPerPage"), Limit("SearchTextCharacters")));
builder.Services.AddSingleton<IEventSource, SampleEventSource>();
builder.Services.AddSingleton<Refusals>();
builder.Services.AddRazorPages();

// The framework's own timeout warning has a stack trace with file paths. Refusals records timeouts instead.
builder.Logging.AddFilter("Microsoft.AspNetCore.Http.Timeouts", LogLevel.Error);

// The refusal page for an unknown host name would go out without our headers, so send none.
builder.Services.Configure<HostFilteringOptions>(options => options.IncludeFailureMessage = false);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = RateLimits.PerAddress(Limit("RequestsPerMinute"), Limit("SearchesPerMinute"));
    options.OnRejected = (rejected, cancellationToken) => rejected.HttpContext.RequestServices
        .GetRequiredService<Refusals>()
        .SlowDownAsync(rejected.HttpContext, cancellationToken);
});

builder.Services.AddRequestTimeouts(options => options.DefaultPolicy = new RequestTimeoutPolicy
{
    Timeout = TimeSpan.FromSeconds(Limit("RequestTimeoutSeconds")),
    TimeoutStatusCode = StatusCodes.Status504GatewayTimeout,
    WriteTimeoutResponse = context =>
    {
        context.RequestServices.GetRequiredService<Refusals>().TooSlow(context);
        return Task.CompletedTask;
    },
});

builder.Services.AddResponseCompression(options =>
{
    // Only public files are compressed. Compressing pages that hold secrets over HTTPS can leak them.
    options.EnableForHttps = true;
    options.MimeTypes = ["text/css", "text/javascript"];
});

var app = builder.Build();

// Order matters: each step wraps the ones below it.
app.UseSecurityHeaders(app.Environment.IsProduction());
app.UseRateLimiter();
app.UseStatusCodePagesWithReExecute("/status/{0}");
app.UseExceptionHandler("/status/500");

app.Use((context, next) =>
{
    var request = context.Request;

    // An error page is only ever read, whatever the failed request was trying to do. It doesn't
    // touch the body either, which may be the very thing that was broken or too slow.
    var showingError = context.Features.Get<IStatusCodeReExecuteFeature>() is not null
        || context.Features.Get<IExceptionHandlerFeature>() is not null;
    if (showingError)
    {
        if (!HttpMethods.IsHead(request.Method))
        {
            request.Method = HttpMethods.Get;
        }

        request.Body = Stream.Null;
        request.ContentLength = 0;
    }

    // Without a content type a body is never read as a form, so it can't stand in for the address
    // and slip past the search limit.
    if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
    {
        request.ContentType = null;
    }

    return next(context);
});

app.UseRequestTimeouts();
app.UseBodyLimit(Limit("RequestBodyBytes")); // Inside the timeout, so a slow body is cut off.
app.UseResponseCompression();
app.UseStaticFiles();
app.UseRouting();
app.Use(RouteGuard.InvokeAsync);

app.MapRazorPages();
app.Map("/health", () => "ok");

app.Run();

public partial class Program;
