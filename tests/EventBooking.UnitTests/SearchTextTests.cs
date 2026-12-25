using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

public class SearchTextTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("    ", "")]
    [InlineData("  jazz  ", "jazz")]
    [InlineData("\tjazz\r\n", "jazz")]
    [InlineData("ja\u0000z\u0007z", "jazz")]
    [InlineData("caf\u00E9 night", "caf\u00E9 night")]
    [InlineData("50% off_now", "50% off_now")]
    [InlineData("<script>", "<script>")]
    public void Clean_keeps_ordinary_text_only(string? input, string expected) =>
        Assert.Equal(expected, SearchText.Clean(input, 100));

    [Fact]
    public void Unpaired_surrogates_are_dropped_and_pairs_kept()
    {
        Assert.Equal("jazz", SearchText.Clean("ja\uD800zz\uDC00", 100));
        Assert.Equal("", SearchText.Clean("\uD800", 100));
        Assert.Equal("a\U0001F389", SearchText.Clean("a\U0001F389", 100));
    }

    [Fact]
    public void Text_is_cut_to_the_limit()
    {
        Assert.Equal("abc", SearchText.Clean("abcdef", 3));
        Assert.Equal("abc", SearchText.Clean("abc", 3));
        Assert.Equal("abc", SearchText.Clean("   abcdef", 3));
        Assert.Equal(new string('a', 100), SearchText.Clean(new string('a', 1_000_000), 100));
    }

    [Fact]
    public void The_cut_never_splits_a_pair()
    {
        Assert.Equal("\U0001F389\U0001F389", SearchText.Clean("\U0001F389\U0001F389\U0001F389", 2));
        Assert.Equal("ab\U0001F389", SearchText.Clean("ab\U0001F389cd", 3));
    }
}
