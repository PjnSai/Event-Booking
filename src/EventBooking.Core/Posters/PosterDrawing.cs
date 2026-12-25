namespace EventBooking.Core.Posters;

public sealed record PosterDrawing(IReadOnlyList<string> Lines, Ink Ink, int Width, int Height, int FillHeight);
