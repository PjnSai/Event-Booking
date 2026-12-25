namespace EventBooking.Web.Security;

internal static class BodyLimit
{
    public static void UseBodyLimit(this IApplicationBuilder app, int maxBytes) =>
        app.Use(async (context, next) =>
        {
            var refusals = context.RequestServices.GetRequiredService<Refusals>();
            try
            {
                // A stated length is refused before any of the body is read. Otherwise all of it is read
                // here, so a bad or slow body is dealt with before any page runs.
                if (context.Request.ContentLength > maxBytes
                    || !await TryBufferBodyAsync(context.Request, maxBytes, context.RequestAborted))
                {
                    await refusals.TooLongAsync(context);
                    return;
                }
            }
            // Kestrel throws this for a body it can't read, such as a badly formed one.
            catch (BadHttpRequestException refused)
            {
                await refusals.UnreadableAsync(context, refused.StatusCode);
                return;
            }

            await next(context);
        });

    // Reads the body into memory, which is safe because it stops at the limit. False means it went over.
    private static async Task<bool> TryBufferBodyAsync(HttpRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        var body = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            int read;
            while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
            {
                body.Write(chunk, 0, read);
                if (body.Length > maxBytes)
                {
                    return false;
                }
            }
        }
        // Kestrel's own, looser limit.
        catch (BadHttpRequestException refused) when (refused.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return false;
        }

        body.Position = 0;
        request.Body = body;
        return true;
    }
}
