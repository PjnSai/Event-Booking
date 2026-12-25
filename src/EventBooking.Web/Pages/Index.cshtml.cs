using EventBooking.Core.Events;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace EventBooking.Web.Pages;

public sealed class IndexModel(IEventSource source, WallLimits limits) : PageModel
{
    public string Search { get; private set; } = "";

    public IReadOnlyList<EventSummary> Events { get; private set; } = [];

    public int SearchMaxLength => limits.SearchTextCharacters;

    public string ResultCount => Events.Count switch
    {
        0 => Search.Length > 0 ? "No events match. Try another day" : "No events yet",
        1 => "1 event",
        var count => $"{count} events",
    };

    public async Task OnGetAsync(string? q, CancellationToken cancellationToken)
    {
        Search = SearchText.Clean(q, limits.SearchTextCharacters);
        Events = await source.GetWallAsync(Search, cancellationToken);
    }
}
