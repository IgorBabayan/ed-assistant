using System.Xml.Linq;

namespace ED.Assistant.Tests.TradeRoute;

/// <summary>
/// The plugin's page: a link import, then one group card per loop styled like the Exobiology route's groups,
/// each opening to a table of its hops; the host theme at run time.
/// </summary>
public sealed class TradeRouteViewLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Icons = "using:Material.Icons.Avalonia";

    private static string ViewPath(string plugin, string view)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "Plugins", plugin, "Views", view);
            if (File.Exists(path))
                return path;
        }

        throw new FileNotFoundException($"{view} not found above the test output folder");
    }

    private static string TradeViewPath() => ViewPath("ED.Assistant.Plugins.TradeRoute", "TradeRouteView.axaml");

    private static XElement LoadView() => XDocument.Load(TradeViewPath()).Root!;

    private static XElement Template(string type) =>
        Assert.Single(LoadView().Element(Avalonia + "UserControl.DataTemplates")!.Elements(Avalonia + "DataTemplate"),
            e => (string?)e.Attribute("DataType") == type);

    [Fact]
    public void Import_IsALinkOnly()
    {
        var view = LoadView();
        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();

        Assert.Contains("{Binding ImportLinkCommand}", commands);
        Assert.Contains("{Binding ClearCommand}", commands);
        Assert.DoesNotContain(commands, c => c?.Contains("File", StringComparison.Ordinal) == true);
        Assert.Equal("{Binding LinkText}", (string?)Assert.Single(view.Descendants(Avalonia + "TextBox")).Attribute("Text"));
    }

    [Fact]
    public void Loops_AreOneVirtualizedList()
    {
        var list = Assert.Single(LoadView().Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute(Xaml + "Name") == "LoopList");

        Assert.Equal("{Binding Loops}", (string?)list.Attribute("ItemsSource"));
        Assert.Single(list.Descendants(Avalonia + "VirtualizingStackPanel"));
        Assert.Equal("ScrollViewer", list.Parent!.Name.LocalName);
    }

    [Fact]
    public void Loop_IsAGroupCard_LikeTheExobiologyRoute()
    {
        var card = Assert.Single(Template("trade:TradeLoopRow").Elements(Avalonia + "Border"));
        Assert.Equal("trade-group-card", (string?)card.Attribute("Classes"));
        Assert.Equal("{Binding IsExpanded}", (string?)card.Attribute("Classes.expanded"));

        // Header: chevron, badge, divider, title over subtitle, pill; it opens and closes the card
        var header = Assert.Single(card.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == "trade-group");
        Assert.Equal("{Binding ToggleCommand}", (string?)header.Attribute("Command"));
        Assert.Equal("{Binding IsExpanded}", (string?)header.Attribute("Classes.expanded"));

        var icons = header.Descendants(Icons + "MaterialIcon").ToArray();
        Assert.Equal(("trade-chevron", "ChevronRight"), ((string?)icons[0].Attribute("Classes"), (string?)icons[0].Attribute("Kind")));
        Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "trade-group-badge");
        Assert.Single(header.Descendants(Avalonia + "Rectangle"), e => (string?)e.Attribute("Classes") == "trade-group-divider");
        Assert.Equal(new[] { "{Binding Title}", "{Binding Subtitle}", "{Binding ProfitText}" },
            header.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Text")));
        Assert.Equal(new[] { "trade-group-title", "trade-group-subtitle", "ed-text s14" },
            header.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Classes")));
        Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "trade-group-pill");

        // The hops live in the card, under a divider, and are built only while it is open
        var hops = Assert.Single(card.Descendants(Avalonia + "ItemsControl"));
        Assert.Equal("{Binding Hops}", (string?)hops.Attribute("ItemsSource"));
        var body = hops.Parent!;
        Assert.Equal("{Binding IsExpanded}", (string?)body.Attribute("IsVisible"));
        Assert.Equal("trade-group-separator", (string?)body.Elements().First().Attribute("Classes"));

        GroupCards.AssertStillWhenPressed(LoadView(), "Button.trade-group");
    }

    [Fact]
    public void GroupCards_AreStyledLikeTheExobiologyRoutes()
    {
        static Dictionary<string, string> Setters(XElement view, string prefix) => view.Element(Avalonia + "UserControl.Styles")!
            .Elements(Avalonia + "Style")
            .Select(s => (Selector: ((string?)s.Attribute("Selector") ?? string.Empty).Split(',')[0].Trim(), Style: s))
            .Where(s => s.Selector.Contains($"{prefix}-group", StringComparison.Ordinal) || s.Selector.Contains($"{prefix}-chevron", StringComparison.Ordinal))
            .SelectMany(s => s.Style.Elements(Avalonia + "Setter").Select(e =>
                (Key: s.Selector.Replace(prefix + "-", "*-", StringComparison.Ordinal) + "|" + (string?)e.Attribute("Property"),
                 Value: (string?)e.Attribute("Value") ?? e.Value)))
            .GroupBy(s => s.Key)
            .ToDictionary(g => g.Key, g => g.First().Value);

        var bio = Setters(XDocument.Load(ViewPath("ED.Assistant.Plugins.ExobiologyRoute", "ExobiologyRouteView.axaml")).Root!, "bio");
        var trade = Setters(LoadView(), "trade");

        // Every look of the Exobiology route's group cards, the same here
        foreach (var part in new[] { "Border.*-group-card", "Border.*-group-card.expanded", "Button.*-group", "Border.*-group-badge",
                     "Rectangle.*-group-divider", "TextBlock.*-group-title", "TextBlock.*-group-subtitle", "Border.*-group-pill",
                     "Rectangle.*-group-separator" })
        {
            var setters = bio.Where(s => s.Key.StartsWith(part + "|", StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(setters);
            foreach (var (key, value) in setters)
                Assert.Equal((key, value), (key, trade.GetValueOrDefault(key)));
        }
    }

    [Fact]
    public void Hop_HasSpanshsColumns_UnderTheirTitles()
    {
        var loop = Template("trade:TradeLoopRow");
        var titles = loop.Descendants(Avalonia + "TextBlock").Where(e => (string?)e.Attribute("Classes") == "ed-column-title").ToArray();
        Assert.Equal(new[] { "FROM", "TO", "DISTANCE (LY)", "COMMODITY", "BUY", "SELL", "PROFIT / T", "SUPPLY", "DEMAND", "UPDATED" },
            titles.Select(e => (string?)e.Attribute("Text")));

        var hop = Template("trade:TradeHopRow");
        var grid = Assert.Single(hop.Descendants(Avalonia + "Grid"));
        // The rows line up under the titles
        Assert.Equal((string?)titles[0].Parent!.Attribute("ColumnDefinitions"), (string?)grid.Attribute("ColumnDefinitions"));

        var bound = hop.Descendants().Select(e => (string?)e.Attribute("Text")).Where(t => t is not null);
        Assert.Equal(new[]
        {
            "{Binding SourceStation}", "{Binding SourceSystem}", "{Binding DestinationStation}", "{Binding DestinationSystem}",
            "{Binding Distance}", "{Binding Commodity}", "{Binding BuyPrice}", "{Binding SellPrice}", "{Binding Profit}",
            "{Binding Supply}", "{Binding Demand}", "{Binding Updated}"
        }, bound);

        // Systems copy themselves for the galaxy map
        Assert.Equal(2, hop.Descendants().Count(e => e.Name.LocalName == "CopyableText"));
    }

    [Fact]
    public void HostBrushes_AreLookedUpAtRunTime() =>
        Assert.DoesNotContain("StaticResource", File.ReadAllText(TradeViewPath()));
}
