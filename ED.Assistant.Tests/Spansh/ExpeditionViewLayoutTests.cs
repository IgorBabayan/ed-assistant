using System.Xml.Linq;
using ED.Assistant.Plugins.Spansh.Views;

namespace ED.Assistant.Tests.Spansh;

/// <summary>The plugin's Expedition page: import controls, two virtualized groups of stops, the host theme at run time.</summary>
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
    public void Groups_AreCards_LikeTheMockup() => GroupCards.AssertLikeTheMockup(LoadView(), "expedition", "MapMarkerPath");

    [Fact]
    public void ImportControls_AndVirtualizedGroups()
    {
        var view = LoadView();

        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Contains("{Binding ImportLinkCommand}", commands);
        Assert.Contains("{Binding ImportFileCommand}", commands);
        Assert.Contains("{Binding ClearCommand}", commands);

        // Two groups, "Not visited" first; each a header that opens it, and a list that builds only the rows on screen
        var lists = view.Descendants(Avalonia + "ItemsControl")
            .Where(e => (string?)e.Attribute("ItemsSource") is "{Binding NotVisited}" or "{Binding Visited}")
            .ToArray();
        Assert.Equal(new[] { "{Binding NotVisited}", "{Binding Visited}" }, lists.Select(e => (string?)e.Attribute("ItemsSource")));
        Assert.Equal(new[] { "NotVisitedList", "VisitedList" }, lists.Select(e => (string?)e.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))));
        Assert.All(lists, list => Assert.Single(list.Descendants(Avalonia + "VirtualizingStackPanel")));
        foreach (var group in new[] { "NotVisited", "Visited" })
        {
            Assert.Contains($"{{Binding Toggle{group}GroupCommand}}", commands);
            var list = lists.Single(e => (string?)e.Attribute("ItemsSource") == $"{{Binding {group}}}");
            Assert.Equal($"{{Binding Is{group}Expanded}}", (string?)list.Parent!.Attribute("IsVisible"));
        }

        // Columns: #, SYSTEM, BODY, JUMPS, VALUE (a button: click to sort)
        var titles = view.Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-column-title")
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();
        Assert.Equal(new[] { "#", "SYSTEM", "BODY", "JUMPS", "{Binding ValueHeader}" },
            titles.Where(t => t is "#" or "SYSTEM" or "BODY" or "JUMPS" or "{Binding ValueHeader}"));
        // The groups are cards with titles of their own, not column titles
        Assert.DoesNotContain("NOT VISITED", titles);
        var sort = Assert.Single(view.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding SortByValueCommand}");
        Assert.Equal("{Binding ValueHeader}", (string?)sort.Descendants(Avalonia + "TextBlock").Single().Attribute("Text"));
    }

    [Fact]
    public void BothGroups_ShareOneStopTemplate_WithAGuardedTick()
    {
        var view = LoadView();

        var template = Assert.Single(view.Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate"));
        Assert.Equal("expeditions:ExpeditionStopRow", (string?)template.Attribute("DataType"));
        Assert.Contains(template.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Bodies}");

        // Only the head of a group can be clicked; the view animates the move, so the button has no command of its own
        var tick = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "expedition-tick");
        Assert.Equal("{Binding CanToggle}", (string?)tick.Attribute("IsEnabled"));
        Assert.Equal("True", (string?)tick.Attribute("ToolTip.ShowOnDisabled"));
        Assert.Null(tick.Attribute("Command"));
    }

    [Fact]
    public void Easing_StartsAtZero_EndsAtOne()
    {
        Assert.Equal((0d, 0.5, 1d), (RowAnimation.EaseInOut(0), RowAnimation.EaseInOut(0.5), RowAnimation.EaseInOut(1)));
        Assert.Equal((0d, 1d), (RowAnimation.EaseOut(0), RowAnimation.EaseOut(1)));
        Assert.True(RowAnimation.EaseOut(0.5) > 0.5);

        var duration = TimeSpan.FromMilliseconds(200);
        Assert.Equal(0.5, RowAnimation.Progress(TimeSpan.FromMilliseconds(100), duration));
        Assert.Equal(1d, RowAnimation.Progress(TimeSpan.FromSeconds(1), duration));
        Assert.Equal(0d, RowAnimation.Progress(TimeSpan.FromMilliseconds(-5), duration));
        Assert.Equal(1d, RowAnimation.Progress(TimeSpan.Zero, TimeSpan.Zero));
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime()
    {
        // A plugin is compiled without the host's resources: StaticResource would fail to load
        Assert.DoesNotContain("StaticResource", File.ReadAllText(ViewPath()));
    }
}
