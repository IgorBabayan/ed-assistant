using System.Collections.Specialized;
using System.Xml.Linq;
using ED.Assistant.Plugins.GalaxyPlotter.ViewModels;
using ED.Assistant.Plugins.GalaxyPlotter.Views;

namespace ED.Assistant.Tests.GalaxyPlotter;

/// <summary>The Galaxy plotter page: link import, the three columns, yellow refuel rows, two virtualized groups.</summary>
public sealed class GalaxyPlotterViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ViewPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Plugins", "ED.Assistant.Plugins.GalaxyPlotter", "Views", "GalaxyPlotterView.axaml");
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException("GalaxyPlotterView.axaml not found above the test output folder");
    }

    private static XElement LoadView() => XDocument.Load(ViewPath()).Root!;

    [Fact]
    public void Groups_AreCards_LikeTheMockup() => GroupCards.AssertLikeTheMockup(LoadView(), "galaxy", "RocketLaunch");

    [Fact]
    public void LinkImportOnly_AndVirtualizedGroups()
    {
        var view = LoadView();

        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Contains("{Binding ImportLinkCommand}", commands);
        Assert.Contains("{Binding ClearCommand}", commands);
        // Only a link is imported: no CSV
        Assert.DoesNotContain("{Binding ImportFileCommand}", commands);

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

        // Columns: SYSTEM NAME, REFUEL, NEUTRON
        var titles = view.Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-column-title")
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();
        Assert.Equal(new[] { "SYSTEM NAME", "REFUEL", "NEUTRON" }, titles.Where(t => t is "SYSTEM NAME" or "REFUEL" or "NEUTRON"));
        // The groups are cards with titles of their own, not column titles
        Assert.DoesNotContain("NOT VISITED", titles);
    }

    [Fact]
    public void BothGroups_ShareOneRowTemplate_YellowRefuel_CopyableSystem_GuardedTick()
    {
        var view = LoadView();

        var template = Assert.Single(view.Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate"));
        Assert.Equal("galaxy:GalaxyJumpRow", (string?)template.Attribute("DataType"));

        // A refuel stop's row is yellow, as on Spansh
        var row = template.Elements(Avalonia + "Border").Single();
        Assert.Equal("{Binding IsRefuel}", (string?)row.Attribute("Classes.refuel"));
        var refuelStyle = Assert.Single(view.Element(Avalonia + "UserControl.Styles")!.Elements(Avalonia + "Style"),
            s => ((string?)s.Attribute("Selector"))!.StartsWith("Border.galaxy-jump.refuel", StringComparison.Ordinal));
        var background = refuelStyle.Elements(Avalonia + "Setter").Single(s => (string?)s.Attribute("Property") == "Background");
        Assert.EndsWith("FFC107", (string?)background.Attribute("Value"));

        // The system name copies itself on a click, like the other pages
        XNamespace views = "using:ED.Assistant.Plugins.GalaxyPlotter.Views";
        var system = Assert.Single(template.Descendants(views + "CopyableText"));
        Assert.Equal("{Binding System}", (string?)system.Attribute("Text"));
        var texts = template.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToArray();
        Assert.Equal(new[] { "{Binding Refuel}", "{Binding Neutron}" }, texts);

        // Only the head of a group can be clicked; the view animates the move, so the button has no command of its own
        var tick = Assert.Single(template.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "galaxy-tick");
        Assert.Equal("{Binding CanToggle}", (string?)tick.Attribute("IsEnabled"));
        Assert.Equal("True", (string?)tick.Attribute("ToolTip.ShowOnDisabled"));
        Assert.Null(tick.Attribute("Command"));

        // The next system is copyable too, and yellow when it is a refuel stop
        var next = Assert.Single(view.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "ed-panel galaxy-next");
        Assert.Equal("{Binding IsNextRefuel}", (string?)next.Attribute("Classes.refuel"));
        Assert.Equal("{Binding NextSystem}", (string?)Assert.Single(next.Descendants(views + "CopyableText")).Attribute("Text"));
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
    public void RowCollection_ATickIsOneMove_ANewListOneReset()
    {
        string a = "A", b = "B", c = "C";
        var list = new RowCollection<string>();
        list.ResetTo([a, b, c]);
        var changes = new List<NotifyCollectionChangedAction>();
        list.CollectionChanged += (_, e) => changes.Add(e.Action);

        list.SyncTo([b, c]);
        list.SyncTo([a, b, c]);
        list.SyncTo([c, a, b]);
        Assert.Equal(new[] { c, a, b }, list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add, NotifyCollectionChangedAction.Move }, changes);

        changes.Clear();
        list.ResetTo([b]);
        list.SyncTo([]);
        Assert.Empty(list);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Reset, NotifyCollectionChangedAction.Reset }, changes);
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime()
    {
        // A plugin is compiled without the host's resources: StaticResource would fail to load
        Assert.DoesNotContain("StaticResource", File.ReadAllText(ViewPath()));
    }
}
