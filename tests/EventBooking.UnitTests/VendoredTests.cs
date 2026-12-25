using System.Security.Cryptography;

namespace EventBooking.UnitTests;

public class VendoredTests
{
    private static string Web => Path.Combine(Make.RepositoryRoot(), "src", "EventBooking.Web");

    private static List<(string Path, string Sha256)> Listed() =>
        [.. File.ReadAllLines(System.IO.Path.Combine(Web, "vendored.txt"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split('|', StringSplitOptions.TrimEntries))
            .Select(parts => (parts[0], parts[3]))];

    private static string Hash(string relative) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(System.IO.Path.Combine(Web, relative))));

    [Fact]
    public void Every_listed_file_matches_its_recorded_hash()
    {
        var listed = Listed();

        Assert.NotEmpty(listed);
        Assert.All(listed, item => Assert.Equal(item.Sha256, Hash(item.Path)));
    }

    [Fact]
    public void Htmx_is_the_agreed_release()
    {
        const string agreed = "d6fdc75f204e6bdefa99b69bf1e6d4ac69b8a364f77929f45c13476b4000f717";

        Assert.Equal(agreed, Hash("wwwroot/js/htmx.min.js"));
        Assert.Contains(("wwwroot/js/htmx.min.js", agreed), Listed());
    }

    // site.js and site.css are ours. Everything else that looks copied must be listed.
    [Fact]
    public void No_copied_script_or_font_is_missing_from_the_list()
    {
        var listed = Listed().Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
        var copied = new[] { "wwwroot/js", "wwwroot/fonts" }
            .SelectMany(folder => Directory.EnumerateFiles(System.IO.Path.Combine(Web, folder)))
            .Select(path => System.IO.Path.GetRelativePath(Web, path).Replace('\\', '/'))
            .Where(path => path != "wwwroot/js/site.js");

        Assert.All(copied, path => Assert.Contains(path, listed));
    }
}
