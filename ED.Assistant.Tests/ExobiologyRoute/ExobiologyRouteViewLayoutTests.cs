using System.Xml.Linq;
using ED.Assistant.Plugins.ExobiologyRoute.Views;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>
/// The plugin's page: import controls, the "Exclude collected" toggle, three columns and a mark,
/// two virtualized groups like the Expedition page, the host theme at run time.
/// </summary>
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
    public void Groups_AreCards_LikeTheMockup() => GroupCards.AssertLikeTheMockup(LoadView(), "bio", "Leaf");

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
        var titles = LoadView().Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-column-title")
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();

        Assert.Equal(new[] { "SYSTEM NAME", "PLANET", "BIOLOGICAL SIGNALS" }, titles.Where(t => t is "SYSTEM NAME" or "PLANET" or "BIOLOGICAL SIGNALS"));
        // The groups are cards with titles of their own, not column titles
        Assert.DoesNotContain("NOT VISITED", titles);
    }

    [Fact]
    public void TwoGroups_NotVisitedFirst_EachAVirtualizedListBehindItsHeader()
    {
        var view = LoadView();
        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();

        var lists = view.Descendants(Avalonia + "ItemsControl")
            .Where(e => (string?)e.Attribute("ItemsSource") is "{Binding NotVisited}" or "{Binding Visited}")
            .ToArray();
        Assert.Equal(new[] { "{Binding NotVisited}", "{Binding Visited}" }, lists.Select(e => (string?)e.Attribute("ItemsSource")));
        Assert.Equal(new[] { "NotVisitedList", "VisitedList" }, lists.Select(e => (string?)e.Attribute(Xaml + "Name")));
        Assert.All(lists, list => Assert.Single(list.Descendants(Avalonia + "VirtualizingStackPanel")));
        foreach (var group in new[] { "NotVisited", "Visited" })
        {
            Assert.Contains($"{{Binding Toggle{group}GroupCommand}}", commands);
            var list = lists.Single(e => (string?)e.Attribute("ItemsSource") == $"{{Binding {group}}}");
            Assert.Equal($"{{Binding Is{group}Expanded}}", (string?)list.Parent!.Attribute("IsVisible"));
        }
    }

    [Fact]
    public void BothGroups_ShareOnePlanetTemplate_WithAMark()
    {
        var template = Assert.Single(LoadView().Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate"),
            e => (string?)e.Attribute("DataType") == "bio:BioPlanetRow");

        var bound = template.Descendants().Select(e => (string?)e.Attribute("Text")).Where(t => t is not null);
        Assert.Equal(new[] { "{Binding System}", "{Binding Body}", "{Binding Signals}" }, bound);

        // The view animates the move, so the mark has no command of its own; any planet can be marked
        var tick = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "bio-tick");
        Assert.Null(tick.Attribute("Command"));
        Assert.Null(tick.Attribute("IsEnabled"));
        Assert.Equal("{Binding ToggleTip}", (string?)tick.Attribute("ToolTip.Tip"));
    }

    [Fact]
    public void SystemHeader_StaysStillWhenPressed_SoTheChevronToggles() =>
        GroupCards.AssertStillWhenPressed(LoadView(), "Button.bio-system-header");

    [Fact]
    public void SystemTemplate_HeaderToggles_TheTreeOfItsPlanets()
    {
        var templates = LoadView().Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate").ToArray();
        Assert.Equal(new[] { "bio:BioPlanetRow", "bio:BioSystemRow" }, templates.Select(e => (string?)e.Attribute("DataType")));
        var template = templates[1];

        // Header: chevron first, then the star badge, the name over "Star system", the "N planets" pill, the signals
        var header = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "bio-system-header");
        Assert.Equal("{Binding ToggleCommand}", (string?)header.Attribute("Command"));
        Assert.Equal("{Binding IsExpanded}", (string?)header.Attribute("Classes.expanded"));

        var icons = header.Descendants().Where(e => e.Name.LocalName == "MaterialIcon").Select(e => (string?)e.Attribute("Kind"));
        Assert.Equal(new[] { "ChevronRight", "StarFourPoints", "Leaf" }, icons);

        var bound = header.Descendants().Select(e => (string?)e.Attribute("Text")).Where(t => t is not null);
        Assert.Equal(new[] { "{Binding System}", "Star system", "{Binding PlanetsText}", "{Binding Signals}" }, bound);
        Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "bio-pill");

        // Planets: built only while the system is open, with their own template
        var planets = Assert.Single(template.Descendants(Avalonia + "ItemsControl"));
        Assert.Equal("{Binding Planets}", (string?)planets.Attribute("ItemsSource"));
        Assert.Equal("{Binding IsExpanded}", (string?)planets.Attribute("IsVisible"));

        var planet = Assert.Single(planets.Descendants(Avalonia + "DataTemplate"));
        Assert.Equal("bio:BioPlanetRow", (string?)planet.Attribute("DataType"));
        var texts = planet.Descendants().Select(e => (string?)e.Attribute("Text")).Where(t => t is not null);
        Assert.Equal(new[] { "{Binding ShortBody}", "{Binding Signals}" }, texts);

        // The tree: a line through every planet but past the last, a branch to each
        var tree = planet.Descendants(Avalonia + "Rectangle").Where(e => (string?)e.Attribute("Classes") == "bio-tree").ToArray();
        Assert.Equal(3, tree.Length);
        Assert.Single(tree, e => (string?)e.Attribute("IsVisible") == "{Binding !IsLastInSystem}");

        // The same mark as a plain row: no command, the view animates it
        var tick = Assert.Single(planet.Descendants(Avalonia + "Button"));
        Assert.Equal("bio-tick", (string?)tick.Attribute("Classes"));
        Assert.Null(tick.Attribute("Command"));
        Assert.Equal("{Binding ToggleTip}", (string?)tick.Attribute("ToolTip.Tip"));
    }

    [Fact]
    public void SystemTemplate_HasAMarkForAllItsPlanets_BesideTheHeader_InLineWithThePlanetsMarks()
    {
        var view = LoadView();
        var template = view.Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate")
            .Single(e => (string?)e.Attribute("DataType") == "bio:BioSystemRow");
        var header = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "bio-system-header");

        // A mark like a planet's (the view finds it by "bio-tick" and animates the move, so it has no command)
        var tick = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "bio-tick bio-system-tick");
        Assert.Null(tick.Attribute("Command"));
        Assert.Equal("{Binding MarkTip}", (string?)tick.Attribute("ToolTip.Tip"));
        Assert.Equal("{Binding IsVisited}", (string?)tick.Attribute("Classes.visited"));
        Assert.Equal("{Binding IsCollected}", (string?)tick.Attribute("Classes.collected"));
        Assert.Equal("{Binding IsVisited, Converter={x:Static bio:BioTexts.TickIcon}}",
            (string?)Assert.Single(tick.Elements()).Attribute("Kind"));

        // Over the header, not in it: a button in a button would open the system as well
        Assert.DoesNotContain(tick, header.Descendants());
        Assert.Equal("Panel", header.Parent!.Name.LocalName);
        var overlay = tick.Parent!;
        Assert.Same(header.Parent, overlay.Parent);
        Assert.True(header.IsBefore(overlay));
        // The overlay must let clicks through to the header: no background
        Assert.Null(overlay.Attribute("Background"));

        // Its column is the header's and the planets' last one, so the marks stand in one line
        Assert.Equal("*,44", (string?)overlay.Attribute("ColumnDefinitions"));
        Assert.Equal("1", (string?)tick.Attribute("Grid.Column"));
        Assert.EndsWith(",44", (string?)header.Elements(Avalonia + "Grid").Single().Attribute("ColumnDefinitions"));

        // Dimmed with its header
        var dimmed = Assert.Single(view.Descendants(Avalonia + "Style"),
            e => (string?)e.Attribute("Selector") == "Button.bio-system-tick.collected, Button.bio-system-tick.visited");
        Assert.Equal("Opacity", (string?)dimmed.Elements(Avalonia + "Setter").Single().Attribute("Property"));
    }

    [Fact]
    public void Easing_StartsAtZero_EndsAtOne()
    {
        Assert.Equal((0d, 0.5, 1d), (RowAnimation.EaseInOut(0), RowAnimation.EaseInOut(0.5), RowAnimation.EaseInOut(1)));
        Assert.Equal((0d, 1d), (RowAnimation.EaseOut(0), RowAnimation.EaseOut(1)));
        Assert.Equal(1d, RowAnimation.Progress(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime() =>
        Assert.DoesNotContain("StaticResource", File.ReadAllText(ViewPath()));
}
