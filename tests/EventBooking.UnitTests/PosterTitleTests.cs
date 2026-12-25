using System.Globalization;
using EventBooking.Core.Posters;

namespace EventBooking.UnitTests;

public class PosterTitleTests
{
    [Fact]
    public void Limits_are_24_characters_and_3_lines()
    {
        Assert.Equal(24, PosterTitle.MaxCharacters);
        Assert.Equal(3, PosterTitle.MaxLines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n ")]
    public void Blank_gives_no_lines(string title) => Assert.Empty(PosterTitle.Lines(title));

    [Theory]
    [InlineData("Jazz", new[] { "JAZZ" })]
    [InlineData("  jazz  ", new[] { "JAZZ" })]
    [InlineData("Open mic", new[] { "OPEN", "MIC" })]
    [InlineData("Big quiz night", new[] { "BIG", "QUIZ", "NIGHT" })]
    [InlineData("Annual General Meeting", new[] { "ANNUAL", "GENERAL", "MEETING" })]
    public void One_to_three_words_get_a_line_each(string title, string[] lines) =>
        Assert.Equal(lines, PosterTitle.Lines(title));

    // Line lengths count the spaces. Each case is worked out from every way of splitting the words in three.
    [Theory]
    // 9/3/6 and 3/9/6 both have a longest line of 9: the longer first line wins.
    [InlineData("AGM night and drinks", new[] { "AGM NIGHT", "AND", "DRINKS" })]
    // 12/5/3 and 12/2/6 tie and share a first line: the longer second line wins.
    [InlineData("Extravaganza is on now", new[] { "EXTRAVAGANZA", "IS ON", "NOW" })]
    // "A B C" is 5 long with spaces, so 3/3/4 beats it. Without counting spaces it would not.
    [InlineData("a b c d jazz", new[] { "A B", "C D", "JAZZ" })]
    [InlineData("Saturday on the green", new[] { "SATURDAY", "ON THE", "GREEN" })]
    public void Four_or_more_words_make_three_lines_with_the_shortest_longest_line(string title, string[] lines) =>
        Assert.Equal(lines, PosterTitle.Lines(title));

    [Fact]
    public void A_long_title_is_cut_to_24_characters_first() =>
        Assert.Equal(
            ["ANNUAL", "GENERAL", "MEETING A"],
            PosterTitle.Lines("Annual General Meeting and Committee Elections"));

    [Fact]
    public void One_long_word_is_cut_to_24_characters_on_one_line() =>
        Assert.Equal(["SUPERCALIFRAGILISTICEXPI"], PosterTitle.Lines("Supercalifragilisticexpialidocious"));

    [Fact]
    public void A_huge_word_is_cut_to_24_characters() =>
        Assert.Equal([new string('X', 24)], PosterTitle.Lines(new string('x', 100_000)));

    [Fact]
    public void Huge_runs_of_words_are_cut_then_split_evenly() =>
        Assert.Equal(
            ["A A A A", "A A A A", "A A A A"],
            PosterTitle.Lines(string.Concat(Enumerable.Repeat("a ", 100_000))));

    [Theory]
    [InlineData("Open\t\tmic\r\nnight")]
    [InlineData("\nOpen   mic \u00A0 night\t")]
    public void Any_run_of_whitespace_becomes_one_break(string title) =>
        Assert.Equal(["OPEN", "MIC", "NIGHT"], PosterTitle.Lines(title));

    [Fact]
    public void Other_control_characters_are_dropped()
    {
        Assert.Equal(["JAZZ"], PosterTitle.Lines("Ja\u0007z\u0000z\u001B"));
        Assert.Empty(PosterTitle.Lines("\u0000\u0007"));
    }

    // Built in the method: an attribute argument would turn a lone surrogate into U+FFFD.
    [Fact]
    public void Unpaired_surrogates_are_dropped()
    {
        Assert.Equal(["JAZZ"], PosterTitle.Lines("Jazz\uD800"));
        Assert.Equal(["JAZZ"], PosterTitle.Lines("\uDC00Jazz"));
        Assert.Equal(["JAZZ"], PosterTitle.Lines("Ja\uD800zz"));
        Assert.Empty(PosterTitle.Lines("\uD800"));
    }

    [Fact]
    public void Accented_letters_are_kept_in_capitals() =>
        Assert.Equal(["CAF\u00C9", "CR\u00C8ME"], PosterTitle.Lines("Caf\u00E9 cr\u00E8me"));

    [Fact]
    public void A_letter_and_a_separate_accent_are_joined() =>
        Assert.Equal(["CAF\u00C9"], PosterTitle.Lines("Cafe\u0301"));

    [Fact]
    public void The_cut_counts_what_a_reader_sees_not_code_units()
    {
        var family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
        var accented = "q\u0301";

        Assert.Equal(
            [string.Concat(Enumerable.Repeat("\U0001F389", 24))],
            PosterTitle.Lines(string.Concat(Enumerable.Repeat("\U0001F389", 30))));
        Assert.Equal(
            [string.Concat(Enumerable.Repeat(family, 24))],
            PosterTitle.Lines(string.Concat(Enumerable.Repeat(family, 30))));
        Assert.Equal(
            [string.Concat(Enumerable.Repeat("Q\u0301", 24))],
            PosterTitle.Lines(string.Concat(Enumerable.Repeat(accented, 30))));
    }

    [Fact]
    public void Emoji_are_words_like_any_other() =>
        Assert.Equal(["\U0001F389", "PARTY"], PosterTitle.Lines("\U0001F389 party"));

    [Fact]
    public void Markup_is_kept_as_plain_words()
    {
        Assert.Equal(["<SCRIPT>"], PosterTitle.Lines("<script>"));
        Assert.Equal(["<B>JAZZ</B>", "&", "\"SOUL\""], PosterTitle.Lines("<b>Jazz</b> & \"Soul\""));
    }

    [Fact]
    public void Capitals_do_not_depend_on_the_servers_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal(["FILM"], PosterTitle.Lines("film"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
