using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace EventBooking.Web.Pages;

public sealed class StatusModel : PageModel
{
    // Error codes only, so a link to this page can't fake a success or a redirect.
    public void OnGet([FromRoute] int? code) =>
        Response.StatusCode = code is >= 400 and <= 599 ? code.Value : StatusCodes.Status404NotFound;
}
