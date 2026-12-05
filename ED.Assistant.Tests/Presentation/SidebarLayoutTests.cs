using System.Xml.Linq;

namespace ED.Assistant.Tests.Presentation;

/// <summary>
/// The sidebar's layout and sizes (items 38–42 px, icons 20–22 px, 14 px titles, 11 px categories,
/// corner radius 8, animations 180–220 ms, Settings fixed at the bottom), checked on the XAML sources.
/// </summary>
public sealed class SidebarLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Shell = "using:ED.Assistant.Presentation.Views.Shell";
    private static readonly XNamespace Controls = "using:ED.Assistant.Presentation.Controls";

    private static readonly string ProjectFolder = FindProjectFolder();

    private static XElement Load(string relativePath) => XDocument.Load(Path.Combine(ProjectFolder, relativePath)).Root!;

    private static XElement Sidebar() => Load("Presentation/Views/Shell/SidebarView.axaml");

    private static string? Setter(string selector, string property) => Load("Presentation/Styles/Shell.axaml")
        .Elements(Avalonia + "Style")
        .Single(e => (string?)e.Attribute("Selector") == selector)
        .Elements(Avalonia + "Setter")
        .Where(e => (string?)e.Attribute("Property") == property)
        .Select(e => (string?)e.Attribute("Value"))
        .SingleOrDefault();

    private static double Number(string? value) => double.Parse(value!, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void NavigationItems_HaveTheRecommendedSizes()
    {
        Assert.InRange(Number(Setter("Button.ed-nav", "Height")), 38, 42);
        Assert.Equal("8", Setter("Button.ed-nav", "CornerRadius"));
        Assert.Equal("14", Setter("Button.ed-nav", "FontSize"));
        Assert.Equal("14", Setter("TextBlock.ed-nav-title", "FontSize"));
        Assert.Equal("11", Setter("TextBlock.ed-nav-category-title", "FontSize"));
        Assert.Equal("40", Setter("Button.ed-rail, Button.ed-sidebar-tool", "Width"));
    }

    [Fact]
    public void PageIcons_Are20Pixels()
    {
        var icon = Sidebar().Descendants(Avalonia + "DataTemplate").Single(e => (string?)e.Attribute(Xaml + "Key") == "NavIcon");

        Assert.All(icon.Descendants().Where(e => e.Attribute("Width") is not null), e =>
        {
            Assert.InRange(Number((string?)e.Attribute("Width")), 20, 22);
            Assert.InRange(Number((string?)e.Attribute("Height")), 20, 22);
        });
    }

    [Fact]
    public void CategoryTitles_AreUppercase()
    {
        var titles = Sidebar().Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-nav-category-title")
            .Select(e => (string?)e.Attribute("Text"))
            .Where(text => text is not null && !text.StartsWith('{'))
            .ToArray();

        Assert.Contains("FAVORITES", titles);
        Assert.All(titles, text => Assert.Equal(text!.ToUpperInvariant(), text));
    }

    [Fact]
    public void Animations_LastTheRecommendedDuration()
    {
        var styles = Load("Presentation/Styles/Shell.axaml");
        var durations = styles.Descendants(Avalonia + "Animation").Select(e => (string?)e.Attribute("Duration"))
            .Concat(styles.Descendants().Where(e => e.Name.LocalName.EndsWith("Transition", StringComparison.Ordinal)
                                                    && ((string?)e.Attribute("Property")) is "RenderTransform" or "Background")
                .Select(e => (string?)e.Attribute("Duration")))
            .ToArray();

        Assert.NotEmpty(durations);
        Assert.All(durations, d => Assert.InRange(TimeSpan.Parse(d!, System.Globalization.CultureInfo.InvariantCulture).TotalMilliseconds, 180, 220));
    }

    [Fact]
    public void BothModes_KeepSettingsFixedAtTheBottom()
    {
        var panes = Sidebar().Descendants(Avalonia + "Grid")
            .Where(e => (string?)e.Attribute("Classes") == "ed-sidebar-pane")
            .ToArray();

        Assert.Equal(new[] { "{Binding IsFull}", "{Binding IsCollapsed}" }, panes.Select(e => (string?)e.Attribute("IsVisible")));
        foreach (var pane in panes)
        {
            Assert.Equal("Auto,*,Auto", (string?)pane.Attribute("RowDefinitions"));

            // The pages scroll in the middle row; Settings is in the last row, outside the scrolling list
            var scroll = Assert.Single(pane.Elements(Avalonia + "ScrollViewer"));
            Assert.Equal("1", (string?)scroll.Attribute("Grid.Row"));

            var settings = Assert.Single(pane.Elements().Where(e => (string?)e.Attribute("Grid.Row") == "2"));
            Assert.Contains(settings.Descendants(Avalonia + "Button"), b => (string?)b.Attribute("Command") == "{Binding SettingsItem.Command}");
            Assert.DoesNotContain(scroll.Descendants(Avalonia + "Button"), b => (string?)b.Attribute("Command") == "{Binding SettingsItem.Command}");
        }
    }

    [Fact]
    public void CollapsedRail_KeepsEveryWayToNavigate()
    {
        var rail = Sidebar().Descendants(Avalonia + "Grid").Single(e => (string?)e.Attribute("IsVisible") == "{Binding IsCollapsed}");
        var bindings = rail.Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();

        // Expand again, quick search, favorites, top-level pages, every group, Settings
        Assert.Contains("{Binding ToggleCollapsedCommand}", bindings);
        Assert.Contains("{Binding QuickSearch.OpenCommand}", bindings);
        Assert.Contains("{Binding FavoritesGroup}", bindings);
        Assert.Contains("{Binding TopItems}", bindings);
        Assert.Contains("{Binding Groups}", bindings);
        Assert.Contains("{Binding SettingsItem.Command}", bindings);

        // A group icon opens its pages in a flyout, on hover and on click
        var group = Sidebar().Descendants(Avalonia + "DataTemplate").Single(e => (string?)e.Attribute(Xaml + "Key") == "RailGroup");
        var button = Assert.Single(group.Elements(Avalonia + "Button"));
        Assert.Equal("OnRailGroupClick", (string?)button.Attribute("Click"));
        Assert.Equal("OnRailPointerEntered", (string?)button.Attribute("PointerEntered"));
        Assert.NotNull(button.Element(Avalonia + "FlyoutBase.AttachedFlyout")?.Element(Avalonia + "Flyout"));
    }

    [Fact]
    public void FlyoutPages_NavigateFromTheClickHandler_NotABoundCommand()
    {
        // Closing the flyout detaches its buttons: a bound Command is gone before Button runs it (regression:
        // pages picked from the collapsed rail did not open)
        var item = Sidebar().Descendants(Avalonia + "DataTemplate").Single(e => (string?)e.Attribute(Xaml + "Key") == "FlyoutItem");
        var button = Assert.Single(item.Elements(Avalonia + "Button"));

        Assert.Equal("OnFlyoutItemClick", (string?)button.Attribute("Click"));
        Assert.Null(button.Attribute("Command"));
    }

    [Theory]
    [InlineData("MenuFlyoutPresenterBackground", "{StaticResource CardBackground}")]
    [InlineData("MenuFlyoutPresenterBorderBrush", "{StaticResource CardBorder}")]
    [InlineData("MenuFlyoutItemBackgroundPointerOver", "{StaticResource NavHoverBackground}")]
    [InlineData("MenuFlyoutItemBackgroundPressed", "{StaticResource NavSelectedBackground}")]
    [InlineData("MenuFlyoutItemForeground", "{StaticResource PrimaryText}")]
    [InlineData("MenuFlyoutItemForegroundPointerOver", "{StaticResource PrimaryText}")]
    public void ContextMenus_UseTheAppColours(string key, string color)
    {
        var theme = Load("Presentation/Styles/Theme.axaml");

        var brush = Assert.Single(theme.Elements(Avalonia + "SolidColorBrush"), e => (string?)e.Attribute(Xaml + "Key") == key);
        Assert.Equal(color, (string?)brush.Attribute("Color"));
    }

    [Fact]
    public void ContextMenus_AreRoundedLikeTheCards()
    {
        Assert.Equal("8", Setter("MenuFlyoutPresenter, ContextMenu", "CornerRadius"));
        Assert.Equal("6", Setter("MenuItem", "CornerRadius"));
        Assert.Equal("{StaticResource DividerBrush}", Setter("MenuFlyoutPresenter Separator, ContextMenu Separator", "Background"));
        Assert.Equal("{StaticResource PrimaryAccentBrush}", Setter("MenuItem:checked", "Foreground"));
    }

    [Fact]
    public void Groups_OpenWithTheCollapsiblePanel()
    {
        var panel = Assert.Single(Sidebar().Descendants(Controls + "CollapsiblePanel"));

        Assert.Equal("{Binding IsExpanded}", (string?)panel.Attribute("IsExpanded"));
        Assert.Equal("{Binding Items}", (string?)panel.Descendants(Avalonia + "ItemsControl").Single().Attribute("ItemsSource"));
    }

    [Fact]
    public void FullSidebar_HasQuickSearchOptionsAndToggle()
    {
        var full = Sidebar().Descendants(Avalonia + "Grid").Single(e => (string?)e.Attribute("IsVisible") == "{Binding IsFull}");
        var commands = full.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();

        Assert.Contains("{Binding QuickSearch.OpenCommand}", commands);
        Assert.Contains("{Binding ToggleCollapsedCommand}", commands);
        Assert.Contains(full.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Flyout") == "{StaticResource SidebarOptions}");

        var options = Sidebar().Descendants(Avalonia + "MenuFlyout").Single(e => (string?)e.Attribute(Xaml + "Key") == "SidebarOptions");
        var items = options.Elements(Avalonia + "MenuItem").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Equal(new[] { "{Binding ToggleAccordionModeCommand}", "{Binding ExpandAllCommand}", "{Binding CollapseAllCommand}" }, items);

        // Favorites are reordered by dragging (code-behind finds the list by name)
        Assert.Contains(full.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute(Xaml + "Name") == "FavoritesList");
    }

    [Fact]
    public void QuickSearch_CoversTheWindowBelowTheTitleBar()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var root = Assert.Single(window.Elements(Avalonia + "Grid"));

        var search = Assert.Single(root.Elements(Shell + "QuickSearchView"));
        Assert.Equal("2", (string?)search.Attribute("Grid.Row"));
        Assert.Equal("2", (string?)search.Attribute("Grid.RowSpan"));
        Assert.Equal("{Binding Sidebar.QuickSearch}", (string?)search.Attribute("DataContext"));

        var view = Load("Presentation/Views/Shell/QuickSearchView.axaml");
        var overlay = view.Elements(Avalonia + "Panel").Single();
        Assert.Equal("{Binding IsOpen}", (string?)overlay.Attribute("IsVisible"));
        Assert.Contains(view.Descendants(Avalonia + "TextBox"), e => (string?)e.Attribute("Text") == "{Binding Query, Mode=TwoWay}");
        Assert.Contains(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Results}");
    }

    private static string FindProjectFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "ED.Assistant");
            if (File.Exists(Path.Combine(project, "ED.Assistant.csproj")))
                return project;
        }

        throw new DirectoryNotFoundException("ED.Assistant project folder not found");
    }
}
