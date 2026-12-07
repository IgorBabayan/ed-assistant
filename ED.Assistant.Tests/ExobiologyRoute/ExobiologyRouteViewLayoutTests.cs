using System.Xml.Linq;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>The plugin's page: import controls, the "Exclude collected" toggle, three columns, one virtualized list.</summary>
public sealed class ExobiologyRouteViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ViewPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Plugins", "ED.Assistant.Plugins.ExobiologyRoute", "Views", "ExobiologyRouteView.axaml");
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException("ExobiologyRouteView.axaml not found above the test output folder");
    }

    private static XElement LoadView() => XDocument.Load(ViewPath()).Root!;

    [Fact]
    public void ImportControls_LikeTheSpanshPlugin()
    {
        var commands = LoadView().Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();

        Assert.Contains("{Binding ImportLinkCommand}", commands);
        Assert.Contains("{Binding ImportFileCommand}", commands);
        Assert.Contains("{Binding ClearCommand}", commands);
    }

    [Fact]
    public void ExcludeCollected_IsAToggle_BoundToTheFilter()
    {
        var toggle = Assert.Single(LoadView().Descendants(Avalonia + "ToggleSwitch"));

        Assert.Equal("{Binding ExcludeCollected}", (string?)toggle.Attribute("IsChecked"));
        Assert.Equal("{Binding CanExcludeCollected}", (string?)toggle.Attribute("IsEnabled"));
        Assert.Equal("Exclude collected", (string?)toggle.Attribute("OnContent"));
    }

    [Fact]
    public void Columns_SystemName_Planet_BiologicalSignals()
    {
        var view = LoadView();

        var titles = view.Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-column-title")
            .Select(e => (string?)e.Attribute("Text"));
        Assert.Equal(new[] { "SYSTEM NAME", "PLANET", "BIOLOGICAL SIGNALS" }, titles);

        var template = Assert.Single(view.Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate"));
        Assert.Equal("bio:BioPlanetRow", (string?)template.Attribute("DataType"));
        var bound = template.Descendants().Select(e => (string?)e.Attribute("Text")).Where(t => t is not null);
        Assert.Equal(new[] { "{Binding System}", "{Binding Body}", "{Binding Signals}" }, bound);
    }

    [Fact]
    public void Planets_AreOneVirtualizedList_ScrolledByItsOwnViewer()
    {
        var list = Assert.Single(LoadView().Descendants(Avalonia + "ItemsControl"));

        Assert.Equal("{Binding Planets}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("PlanetList", (string?)list.Attribute(Xaml + "Name"));
        Assert.Single(list.Descendants(Avalonia + "VirtualizingStackPanel"));
        // The panel only virtualizes when the ScrollViewer is its own: a list inside an outer one builds every row
        var viewer = Assert.Single(list.Descendants(Avalonia + "ScrollViewer"));
        Assert.Single(viewer.Descendants(Avalonia + "ItemsPresenter"));
        Assert.Empty(list.Ancestors(Avalonia + "ScrollViewer"));
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime() =>
        Assert.DoesNotContain("StaticResource", File.ReadAllText(ViewPath()));
}
