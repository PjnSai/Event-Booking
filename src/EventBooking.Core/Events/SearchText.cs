using System.Text;

namespace EventBooking.Core.Events;

public static class SearchText
{
    public static string Clean(string? input, int maxCharacters)
    {
        var printable = string.Concat(Characters.WholeRunes(input ?? "").Where(rune => !Rune.IsControl(rune)));

        // Counted in runes, so an emoji is never cut in half.
        return string.Concat(Characters.WholeRunes(printable.Trim()).Take(maxCharacters));
    }
}
