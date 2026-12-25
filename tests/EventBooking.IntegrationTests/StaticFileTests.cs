using System.IO.Compression;
using System.Net;

namespace EventBooking.IntegrationTests;

// SPEC.md section 8: under 50 KB of compressed JavaScript.
public class StaticFileTests
{
    private const int Budget = 50 * 1024;

    private static async Task<(int Bytes, bool Compressed)> Fetch(HttpClient client, string url)
    {
        using var response = await client.Request(url, headers: ("Accept-Encoding", "br, gzip"));
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} gave {(int)response.StatusCode}.");
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        return (bytes.Length, response.Content.Headers.ContentEncoding.Count > 0);
    }

    private static string WebRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "EventBooking.slnx")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        return Path.Combine(folder.FullName, "src", "EventBooking.Web", "wwwroot");
    }

    [Fact]
    public void All_shipped_scripts_together_compress_to_under_50_KB()
    {
        var files = Directory.GetFiles(WebRoot(), "*.js", SearchOption.AllDirectories);
        Assert.Contains(files, file => Path.GetFileName(file) == "site.js");

        long total = 0;
        foreach (var file in files)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(File.ReadAllBytes(file));
            }

            total += output.Length;
        }

        Assert.True(total < Budget, $"{total} bytes of compressed JavaScript.");
    }

    [Fact]
    public async Task Scripts_and_styles_are_sent_compressed_and_pages_are_not()
    {
        using var factory = new AppFactory { Events = new ListSource(Events.Make()) };
        using var client = factory.CreateClient();
        var page = await client.Page("/");

        var scripts = page.QuerySelectorAll("script[src]").Select(item => item.GetAttribute("src")!).ToList();
        var styles = page.QuerySelectorAll("link[rel=stylesheet]").Select(item => item.GetAttribute("href")!).ToList();
        Assert.NotEmpty(scripts);
        Assert.NotEmpty(styles);

        var sent = 0;
        foreach (var url in scripts)
        {
            var (bytes, compressed) = await Fetch(client, url);
            Assert.True(compressed, $"{url} was not compressed.");
            sent += bytes;
        }

        foreach (var url in styles)
        {
            Assert.True((await Fetch(client, url)).Compressed, $"{url} was not compressed.");
        }

        Assert.True(sent < Budget, $"{sent} bytes of JavaScript sent.");
        Assert.False((await Fetch(client, "/")).Compressed, "The page was compressed.");
    }

    [Fact]
    public async Task The_own_script_tells_a_slowed_searcher()
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request("/js/site.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var script = await response.Text();
        Assert.Contains("Slow down a little", script, StringComparison.Ordinal);
        Assert.Contains("result-count", script, StringComparison.Ordinal);
        Assert.Contains("429", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/appsettings.json")]
    [InlineData("/vendored.txt")]
    [InlineData("/js/../../appsettings.json")]
    [InlineData("/%2e%2e/appsettings.json")]
    public async Task Nothing_outside_the_public_folder_is_served(string url)
    {
        using var factory = new AppFactory();
        using var client = factory.CreateClient();

        using var response = await client.Request(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Page not found", await response.Text(), StringComparison.Ordinal);
    }
}
