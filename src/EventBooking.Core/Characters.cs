using System.Text;

namespace EventBooking.Core;

internal static class Characters
{
    // string.EnumerateRunes would turn half a surrogate pair into a "?" symbol. We want it gone.
    public static IEnumerable<Rune> WholeRunes(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (Rune.TryGetRuneAt(text, index, out var rune))
            {
                yield return rune;
                index += rune.Utf16SequenceLength;
            }
            else
            {
                index++;
            }
        }
    }
}
