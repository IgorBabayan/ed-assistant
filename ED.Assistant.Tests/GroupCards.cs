using System.Xml.Linq;

namespace ED.Assistant.Tests;

/// <summary>
/// The "Not visited" / "Visited" groups of the route pages (Exobiology route, Galaxy plotter, Expedition):
/// each a card whose header holds a chevron, a badge, the title over a subtitle and a pill with the count,
/// with its virtualized rows opening inside the card under a divider.
/// </summary>
internal static class GroupCards
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Icons = "using:Material.Icons.Avalonia";

    /// <param name="view">The page's root element.</param>
    /// <param name="prefix">The page's class prefix ("bio", "galaxy", "expedition").</param>
    /// <param name="visitedIcon">The badge of the "Visited" card: the page's own icon.</param>
    public static void AssertLikeTheMockup(XElement view, string prefix, string visitedIcon)
    {
        var cards = view.Descendants(Avalonia + "Border")
            .Where(e => (string?)e.Attribute("Classes") == $"{prefix}-group-card")
            .ToArray();
        Assert.Equal(2, cards.Length);

        var groups = new[]
        {
            (Group: "NotVisited", Title: "NOT VISITED", Icon: "AccessPoint", List: "NotVisitedList"),
            (Group: "Visited", Title: "VISITED", Icon: visitedIcon, List: "VisitedList"),
        };
        foreach (var (card, g) in cards.Zip(groups))
        {
            var expanded = $"{{Binding Is{g.Group}Expanded}}";
            Assert.Equal(expanded, (string?)card.Attribute("Classes.expanded"));

            // The header opens and closes the card
            var header = Assert.Single(card.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Classes") == $"{prefix}-group");
            Assert.Equal($"{{Binding Toggle{g.Group}GroupCommand}}", (string?)header.Attribute("Command"));
            Assert.Equal(expanded, (string?)header.Attribute("Classes.expanded"));

            var icons = header.Descendants(Icons + "MaterialIcon").ToArray();
            Assert.Equal($"{prefix}-chevron", (string?)icons[0].Attribute("Classes"));
            Assert.Equal("ChevronRight", (string?)icons[0].Attribute("Kind"));
            var badge = Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == $"{prefix}-group-badge");
            Assert.Equal(g.Icon, (string?)Assert.Single(badge.Elements(Icons + "MaterialIcon")).Attribute("Kind"));
            Assert.Single(header.Descendants(Avalonia + "Rectangle"), e => (string?)e.Attribute("Classes") == $"{prefix}-group-divider");

            Assert.Equal(g.Title, (string?)Text(header, $"{prefix}-group-title").Attribute("Text"));
            Assert.False(string.IsNullOrWhiteSpace((string?)Text(header, $"{prefix}-group-subtitle").Attribute("Text")));
            var pill = Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == $"{prefix}-group-pill");
            Assert.Equal($"{{Binding {g.Group}Summary}}", (string?)pill.Descendants(Avalonia + "TextBlock").Single().Attribute("Text"));

            // The rows live in the card, under a divider, and are built only while it is open
            var list = Assert.Single(card.Descendants(Avalonia + "ItemsControl"));
            Assert.Equal(g.List, (string?)list.Attribute(Xaml + "Name"));
            var body = list.Parent!;
            Assert.Equal(expanded, (string?)body.Attribute("IsVisible"));
            Assert.Equal($"{prefix}-group-separator", (string?)body.Elements().First().Attribute("Classes"));
        }

        // Every part is styled from the host theme
        var selectors = view.Element(Avalonia + "UserControl.Styles")!.Elements(Avalonia + "Style")
            .Select(s => (string?)s.Attribute("Selector"))
            .ToArray();
        foreach (var part in new[] { "Border.{0}-group-card", "Border.{0}-group-card.expanded", "Button.{0}-group", "Border.{0}-group-badge",
                     "Rectangle.{0}-group-divider", "TextBlock.{0}-group-title", "TextBlock.{0}-group-subtitle", "Border.{0}-group-pill",
                     "Rectangle.{0}-group-separator" })
            Assert.Contains(string.Format(part, prefix), selectors);

        AssertStillWhenPressed(view, $"Button.{prefix}-group");
    }

    /// <summary>
    /// The theme shrinks a pressed button to 98%; on a row as wide as the page that pulls the left edge, where the
    /// chevron sits, out from under the pointer and the click is lost. The page must keep <paramref name="button"/> still.
    /// </summary>
    public static void AssertStillWhenPressed(XElement view, string button)
    {
        var pressed = view.Element(Avalonia + "UserControl.Styles")!.Elements(Avalonia + "Style")
            .Where(s => ((string?)s.Attribute("Selector") ?? string.Empty).Split(',').Select(p => p.Trim()).Contains($"{button}:pressed"))
            .SelectMany(s => s.Elements(Avalonia + "Setter"))
            .Where(e => (string?)e.Attribute("Property") == "RenderTransform");

        Assert.Equal("{x:Null}", (string?)Assert.Single(pressed).Attribute("Value"));
    }

    private static XElement Text(XElement header, string classes) =>
        Assert.Single(header.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == classes);
}
