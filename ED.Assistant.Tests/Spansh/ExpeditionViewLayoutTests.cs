using System.Xml.Linq;

namespace ED.Assistant.Tests.Spansh;

/// <summary>The plugin's Expedition page: import controls, a virtualized stop list, the host theme at run time.</summary>
public sealed class ExpeditionViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private static string ViewPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Plugins", "ED.Assistant.Plugins.Spansh", "Views", "ExpeditionView.axaml");
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException("ExpeditionView.axaml not found above the test output folder");
    }

    private static XElement LoadView() => XDocument.Load(ViewPath()).Root!;

    [Fact]
    public void ImportControls_AndVirtualizedStops()
    {
        var view = LoadView();

        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Contains("{Binding ImportLinkCommand}", commands);
        Assert.Contains("{Binding ImportFileCommand}", commands);
        Assert.Contains("{Binding ClearCommand}", commands);

        // Routes run to hundreds of stops: only the rows on screen are built
        var stops = Assert.Single(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Stops}");
        Assert.Single(stops.Descendants(Avalonia + "VirtualizingStackPanel"));

        // Columns: #, SYSTEM, BODY, JUMPS, VALUE (a button: click to sort); the BODY cell lists every body of the stop
        var titles = view.Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-column-title")
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();
        Assert.Equal(new[] { "#", "SYSTEM", "BODY", "JUMPS", "{Binding ValueHeader}" },
            titles.Where(t => t is "#" or "SYSTEM" or "BODY" or "JUMPS" or "{Binding ValueHeader}"));
        var sort = Assert.Single(view.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding SortByValueCommand}");
        Assert.Equal("{Binding ValueHeader}", (string?)sort.Descendants(Avalonia + "TextBlock").Single().Attribute("Text"));
        Assert.Contains(stops.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Bodies}");
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime()
    {
        // A plugin is compiled without the host's resources: StaticResource would fail to load
        Assert.DoesNotContain("StaticResource", File.ReadAllText(ViewPath()));
    }
}
