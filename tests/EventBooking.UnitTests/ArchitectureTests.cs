using System.Text.Json;
using System.Xml.Linq;
using EventBooking.Core.Events;

namespace EventBooking.UnitTests;

// docs/architecture.md: Web uses Core and Data. Data uses Core. Core uses nothing.
public class ArchitectureTests
{
    private static XDocument Project(string name) =>
        XDocument.Load(Path.Combine(Make.RepositoryRoot(), "src", name, name + ".csproj"));

    private static IEnumerable<string> ProjectReferences(string name) =>
        Project(name).Descendants("ProjectReference")
            .Select(item => Path.GetFileNameWithoutExtension(item.Attribute("Include")!.Value.Replace('\\', '/')))
            .Order(StringComparer.Ordinal);

    [Fact]
    public void Core_has_no_project_package_or_framework_references()
    {
        var project = Project("EventBooking.Core");

        Assert.Empty(project.Descendants("ProjectReference"));
        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Empty(project.Descendants("FrameworkReference"));
        Assert.Empty(project.Descendants("Reference"));
        Assert.Equal("Microsoft.NET.Sdk", project.Root!.Attribute("Sdk")!.Value);
    }

    [Fact]
    public void Core_locks_no_packages()
    {
        var path = Path.Combine(Make.RepositoryRoot(), "src", "EventBooking.Core", "packages.lock.json");
        using var lockFile = JsonDocument.Parse(File.ReadAllText(path));

        foreach (var framework in lockFile.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            Assert.Empty(framework.Value.EnumerateObject());
        }
    }

    [Fact]
    public void Compiled_Core_refers_only_to_dotnet()
    {
        var names = typeof(EventSummary).Assembly.GetReferencedAssemblies().Select(item => item.Name!).ToList();

        Assert.All(names, name => Assert.True(
            name == "netstandard" || (name.StartsWith("System.", StringComparison.Ordinal)),
            $"Core refers to {name}."));
    }

    [Fact]
    public void Data_uses_only_Core_and_Web_uses_Core_and_Data()
    {
        Assert.Equal(["EventBooking.Core"], ProjectReferences("EventBooking.Data"));
        Assert.Equal(["EventBooking.Core", "EventBooking.Data"], ProjectReferences("EventBooking.Web"));
    }

    // T-06: Razor escapes output. Raw HTML would switch that off.
    [Fact]
    public void No_source_file_writes_raw_HTML()
    {
        var sources = Directory.EnumerateFiles(Path.Combine(Make.RepositoryRoot(), "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".cshtml", StringComparison.Ordinal))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

        Assert.All(sources, path =>
        {
            var text = File.ReadAllText(path);
            Assert.DoesNotContain("Html.Raw", text, StringComparison.Ordinal);
            Assert.DoesNotContain("HtmlString", text, StringComparison.Ordinal);
        });
    }
}
