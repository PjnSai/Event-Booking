# Event Booking

A free event booking site in the style of a wall of gig posters. A poster fills with colour as places are booked.

This is an early stage of the project. So far there is one page: a wall of made-up events with search. There are no accounts and no booking yet, and nothing is hosted.

## What works now

- Posters drawn by the server as SVG from each event's title, category and places booked. No images are stored.
- Every poster also says its date, place, category and places left in text.
- Search that works without JavaScript, and updates as you type with it.
- Security headers, request, size and time limits, and start-up checks that refuse unsafe settings.

## How it's built

ASP.NET Core 10 with Razor Pages and htmx, and hand-written CSS. PostgreSQL will arrive with accounts.

| Folder | Holds |
|---|---|
| `src/EventBooking.Core` | Rules: posters, places left, search. No web or database code |
| `src/EventBooking.Data` | Empty until the database arrives |
| `src/EventBooking.Web` | Pages, headers, limits and static files |
| `tests` | Unit tests, web tests and browser tests |
| `scripts` | The one command that checks everything |

## Run it

You need the .NET 10 SDK.

```powershell
dotnet run --project src/EventBooking.Web --urls http://localhost:5000
```

Then open http://localhost:5000.

## Check it

You also need Docker running. This builds, tests, scans for secrets and checks package licences. The first run downloads a browser for the tests.

```powershell
powershell -ExecutionPolicy Bypass -File scripts/verify.ps1
```

Add `-Container` to also build the container image, scan it and start it. GitHub Actions runs this on every pull request.

`compose.yaml` starts PostgreSQL and a local mail catcher for later stages. The app doesn't use them yet.

## Security

- Every response sends a strict content security policy and refuses to be framed.
- Titles and search text are escaped, and the content security policy blocks inline scripts as a second layer.
- One address is slowed when it sends too many requests or searches.
- Search text is never written to the logs.
- Packages, container images and pipeline steps are pinned, and scanned on each change.

## Known limits

- The events are invented. Don't try to go to them.
- Behind a hosting proxy, every visitor may count as one address for the request limits. This needs measuring on the host.
- The limits are kept in memory, so they assume one copy of the app.
- Very long or unusual titles can look stretched on a poster.
- Not yet checked with a screen reader or on a real phone.

## What's next

Accounts by invitation, then finding events, booking that can't oversell, and tickets.

## Licence

No licence has been chosen yet, so normal copyright applies.
