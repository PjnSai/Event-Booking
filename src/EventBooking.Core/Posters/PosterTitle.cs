using System.Globalization;
using System.Text;

namespace EventBooking.Core.Posters;

public static class PosterTitle
{
    public const int MaxCharacters = 24;
    public const int MaxLines = 3;

    public static IReadOnlyList<string> Lines(string title)
    {
        var words = Shorten(title).ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= MaxLines ? words : Balance(words);
    }

    // Tidies the title, then cuts it to what a reader would count as 24 characters.
    private static string Shorten(string title)
    {
        var printable = new StringBuilder();
        foreach (var rune in Characters.WholeRunes(title))
        {
            if (Rune.IsWhiteSpace(rune))
            {
                printable.Append(' ');
            }
            else if (!Rune.IsControl(rune) && rune.Value != 0xFFFE) // Normalize throws on U+FFFE.
            {
                printable.Append(rune.ToString());
            }
        }

        var tidy = string.Join(
            ' ',
            printable.ToString().Normalize(NormalizationForm.FormC).Split(' ', StringSplitOptions.RemoveEmptyEntries));

        return Length(tidy) <= MaxCharacters
            ? tidy
            : new StringInfo(tidy).SubstringByTextElements(0, MaxCharacters);
    }

    // Tries every way of breaking the words into three lines. At 24 characters there are very few.
    private static string[] Balance(string[] words)
    {
        var choices =
            from second in Enumerable.Range(1, words.Length - 2)
            from third in Enumerable.Range(second + 1, words.Length - second - 1)
            select new[]
            {
                string.Join(' ', words[..second]),
                string.Join(' ', words[second..third]),
                string.Join(' ', words[third..]),
            };

        return choices
            .OrderBy(lines => lines.Max(Length))
            .ThenByDescending(lines => Length(lines[0]))
            .ThenByDescending(lines => Length(lines[1]))
            .First();
    }

    private static int Length(string text) => new StringInfo(text).LengthInTextElements;
}
