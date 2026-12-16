using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ED.Assistant.Presentation.ViewModels.Dashboard;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Tests.Presentation;

/// <summary>
/// The shell and dashboard follow the ED Assistant design (ED-Assistant.figcraft).
/// Checked on the XAML sources and assets, so no UI thread is needed.
/// </summary>
public sealed partial class DesignLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Shell = "using:ED.Assistant.Presentation.Views.Shell";

    private static readonly string ProjectFolder = FindProjectFolder();

    [GeneratedRegex(@"(?:avares://ED\.Assistant)?/Assets/UI/[A-Za-z0-9_\-/]+\.png")]
    private static partial Regex AssetReference();

    public static TheoryData<string> ReferencedAssets()
    {
        var data = new TheoryData<string>();
        foreach (var asset in FindReferencedAssets())
            data.Add(asset);

        return data;
    }

    // Plain strings: enumerating TheoryData itself is ambiguous (it exposes several row types)
    private static IEnumerable<string> FindReferencedAssets()
    {
        var xaml = Directory.EnumerateFiles(ProjectFolder, "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(file => AssetReference().Matches(File.ReadAllText(file)).Select(match => match.Value));

        // Pictures picked in code: the sidebar and the recent events glyphs
        var code = new[] { typeof(NavigationIcons), typeof(DashboardIcons) }
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!);

        return xaml.Concat(code)
            .Select(path => path.Replace("avares://ED.Assistant", string.Empty, StringComparison.Ordinal))
            .Distinct()
            .Order();
    }

    [Fact]
    public void ReferencedAssets_FindsTheDesignPictures()
    {
        var assets = FindReferencedAssets().ToArray();

        Assert.Contains("/Assets/UI/Icons/nav-dashboard.png", assets);
        Assert.Contains("/Assets/UI/Art/system-planet.png", assets);
        Assert.Contains("/Assets/UI/Icons/event-location.png", assets);
        Assert.Contains("/Assets/UI/Icons/event-scan.png", assets);
    }

    [Theory]
    [MemberData(nameof(ReferencedAssets))]
    public void ReferencedAsset_Exists(string asset)
        => Assert.True(File.Exists(Path.Combine(ProjectFolder, asset.TrimStart('/'))), $"{asset} is referenced but missing");

    [Fact]
    public void Icons_HaveTransparentBackgrounds()
    {
        // PNG colour type (byte 25 of the IHDR chunk): 6 = RGBA. Icons sit on several surfaces
        // (sidebar, selected item, cards), so none may carry the mockup's background.
        var icons = Directory.EnumerateFiles(Path.Combine(ProjectFolder, "Assets", "UI", "Icons"), "*.png").ToArray();

        Assert.NotEmpty(icons);
        Assert.All(icons, icon => Assert.True(File.ReadAllBytes(icon)[25] == 6, $"{Path.GetFileName(icon)} has no alpha channel"));
    }

    [Theory]
    [InlineData("ColorBackground", "#08141E")]
    [InlineData("HeaderBackground", "#0A1924")]
    [InlineData("SidebarBackground", "#081A26")]
    [InlineData("StatusBarBackground", "#081923")]
    [InlineData("Divider", "#28404F")]
    [InlineData("CardBackground", "#0B2232")]
    [InlineData("CardBackgroundAlt", "#0B202D")]
    [InlineData("QuickActionsBackground", "#0C2432")]
    [InlineData("CardBorder", "#28546C")]
    [InlineData("PrimaryAccent", "#26D4EF")]
    [InlineData("PrimaryText", "#EAF4FB")]
    [InlineData("SecondaryText", "#A4C5D9")]
    [InlineData("HeadingText", "#66E5F5")]
    [InlineData("SubtitleText", "#81C7EE")]
    [InlineData("NavSelectedBackground", "#064358")]
    [InlineData("ButtonBorder", "#46DCE9")]
    [InlineData("PrimaryButtonBackground", "#12CCE1")]
    [InlineData("PrimaryButtonText", "#041A23")]
    [InlineData("SecondaryButtonBackground", "#102A38")]
    [InlineData("SecondaryButtonText", "#EFFAFF")]
    [InlineData("WarningBorder", "#E9A23D")]
    [InlineData("WarningBackground", "#35231B")]
    [InlineData("BadgeBackground", "#173243")]
    [InlineData("TimelineConnector", "#278BA3")]
    [InlineData("FuelSegment", "#25DBEA")]
    [InlineData("CaptionButtonHover", "#173C4F")]
    [InlineData("CaptionButtonPressed", "#064358")]
    [InlineData("InputBackground", "#0A1C29")]
    [InlineData("RowBackground", "#0B1D2A")]
    [InlineData("RowSelectedBackground", "#0C3040")]
    [InlineData("MeterTrack", "#1B3445")]
    public void Theme_UsesTheDesignPalette(string key, string color)
    {
        var theme = Load("Presentation/Styles/Theme.axaml");

        var element = Assert.Single(theme.Elements(Avalonia + "Color"), e => (string?)e.Attribute(Xaml + "Key") == key);
        Assert.Equal(color, element.Value, ignoreCase: true);
    }

    [Fact]
    public void App_IncludesTheShellStyles_AndNoDockStyles()
    {
        var app = Load("App/App.axaml");
        var styles = app.Descendants(Avalonia + "StyleInclude").Select(e => (string?)e.Attribute("Source")).ToArray();

        Assert.Contains("avares://ED.Assistant/Presentation/Styles/Shell.axaml", styles);
        Assert.Contains("avares://ED.Assistant/Presentation/Styles/Pages.axaml", styles);
        Assert.DoesNotContain(styles, source => source!.EndsWith("Dock.axaml", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(ProjectFolder, "Presentation", "Styles", "Dock.axaml")));
    }

    [Fact]
    public void MainWindow_HasTheDesignFrame()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");

        Assert.Equal("1700", (string?)window.Attribute("Width"));
        Assert.Equal("928", (string?)window.Attribute("Height"));

        var root = Assert.Single(window.Elements(Avalonia + "Grid"));
        Assert.Equal("73,1,*,52", (string?)root.Attribute("RowDefinitions"));

        // The sidebar sizes itself: 232 px, or 64 px collapsed
        var body = root.Elements(Avalonia + "Grid").Single(e => (string?)e.Attribute("Grid.Row") == "2");
        Assert.Equal("Auto,1,*", (string?)body.Attribute("ColumnDefinitions"));

        var sidebar = Assert.Single(body.Elements(Shell + "SidebarView"));
        Assert.Equal("0", (string?)sidebar.Attribute("Grid.Column"));
        Assert.Equal("{Binding Sidebar}", (string?)sidebar.Attribute("DataContext"));
    }

    [Fact]
    public void MainWindow_SidebarReplacesTheDock()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var sidebar = Load("Presentation/Views/Shell/SidebarView.axaml");

        Assert.DoesNotContain(window.Descendants(), e => ((string?)e.Attribute("Classes"))?.Contains("dock") == true);
        Assert.DoesNotContain(sidebar.Descendants(), e => ((string?)e.Attribute("Classes"))?.Contains("dock") == true);

        var sources = sidebar.Descendants(Avalonia + "ItemsControl").Select(e => (string?)e.Attribute("ItemsSource")).ToArray();
        Assert.Contains("{Binding Favorites}", sources);
        Assert.Contains("{Binding TopItems}", sources);
        Assert.Contains("{Binding Groups}", sources);
        Assert.Contains("{Binding Items}", sources);

        // The page template, the flyout page template and Settings
        var navButtons = sidebar.Descendants(Avalonia + "Button").Where(e => (string?)e.Attribute("Classes") == "ed-nav").ToArray();
        Assert.Equal(3, navButtons.Length);
        Assert.Contains(navButtons, button => (string?)button.Attribute("Command") == "{Binding SettingsItem.Command}");
    }

    [Fact]
    public void MainWindow_StatusBarShowsTheSession()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var texts = window.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToArray();

        Assert.Contains("{Binding Session.WatchStatus}", texts);
        Assert.Contains("{Binding Session.JournalFolderStatus}", texts);
        Assert.Contains("{Binding LogFile}", texts);
        Assert.Contains("{Binding VersionText}", texts);
    }

    [Theory]
    [InlineData("CaptionButtonBackground", "{StaticResource CaptionButtonHover}")]
    [InlineData("CaptionButtonBorderBrush", "{StaticResource CaptionButtonPressed}")]
    public void Theme_CaptionButtonHoverAndPressed_UseTheDesignColours(string key, string color)
    {
        // Fluent's dark theme has a brown hover (#1D170F) and a light grey pressed fill for minimize / maximize
        var theme = Load("Presentation/Styles/Theme.axaml");

        var brush = Assert.Single(theme.Elements(Avalonia + "SolidColorBrush"), e => (string?)e.Attribute(Xaml + "Key") == key);
        Assert.Equal(color, (string?)brush.Attribute("Color"));
    }

    [Theory]
    [InlineData("TextControlBackground", "{StaticResource InputBackground}")]
    [InlineData("TextControlBackgroundFocused", "{StaticResource InputBackground}")]
    [InlineData("TextControlForeground", "{StaticResource PrimaryText}")]
    [InlineData("TextControlForegroundFocused", "{StaticResource PrimaryText}")]
    [InlineData("ToggleSwitchFillOn", "{StaticResource PrimaryButtonBackground}")]
    [InlineData("SliderTrackValueFill", "{StaticResource PrimaryAccent}")]
    [InlineData("CheckBoxCheckBackgroundFillChecked", "{StaticResource PrimaryButtonBackground}")]
    public void Theme_FluentControlsUseTheDesignColours(string key, string color)
    {
        // Same look whatever the OS theme and accent colour
        var theme = Load("Presentation/Styles/Theme.axaml");

        var brush = Assert.Single(theme.Elements(Avalonia + "SolidColorBrush"), e => (string?)e.Attribute(Xaml + "Key") == key);
        Assert.Equal(color, (string?)brush.Attribute("Color"));
    }

    [Fact]
    public void MainWindow_StatusBarTextsCannotOverlap()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var root = Assert.Single(window.Elements(Avalonia + "Grid"));
        var statusBar = root.Elements(Avalonia + "Border").Single(e => (string?)e.Attribute("Grid.Row") == "3");

        var grid = Assert.Single(statusBar.Elements(Avalonia + "Grid"));
        Assert.Equal("True", (string?)grid.Attribute("ClipToBounds"));

        // The session block clips at its own column instead of running under the status message
        var session = grid.Elements(Avalonia + "StackPanel").Single(e => (string?)e.Attribute("Grid.Column") == "0");
        Assert.Equal("True", (string?)session.Attribute("ClipToBounds"));

        // Every text that can be long is limited (and trimmed by its ed-text class)
        foreach (var binding in new[] { "{Binding Session.WatchStatus}", "{Binding Session.JournalFolderStatus}", "{Binding LogFile}", "{Binding Status}" })
        {
            var text = Assert.Single(grid.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == binding);
            Assert.NotNull(text.Attribute("MaxWidth"));
            Assert.StartsWith("ed-text", (string?)text.Attribute("Classes"));
        }
    }

    [Fact]
    public void Materials_HasTheDesignLayout()
    {
        var view = Load("Presentation/Views/Material/MaterialView.axaml");

        AssertTexts(view, "Materials", "Total", "Raw", "Manufactured", "Encoded", "Inventory Capacity", "Grade (max)", "CAPACITY");
        AssertTexts(view, "MATERIAL", "TYPE", "GRADE", "AMOUNT");
        AssertVirtualizedTable(view, "{Binding FilteredMaterials}");
        Assert.Contains(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding GradeFilters}");
        Assert.Contains(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding CategoryFilters}");
    }

    [Fact]
    public void ShipLocker_HasTheDesignLayout()
    {
        var view = Load("Presentation/Views/ShipLocker/ShipLockerView.axaml");

        AssertTexts(view, "Ship Locker", "Total Items", "Components", "Consumables", "Data", "Low Stock", "Stock", "STOCK");
        AssertTexts(view, "ITEM", "TYPE", "CAPACITY");
        AssertVirtualizedTable(view, "{Binding FilteredItems}");
        Assert.Contains(view.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding ShowLowStockCommand}");
    }

    [Fact]
    public void System_HasTheDesignCards()
    {
        var view = Load("Presentation/Views/System/SystemView.axaml");
        var headings = view.Descendants(Avalonia + "TextBlock")
            .Where(e => (string?)e.Attribute("Classes") == "ed-heading")
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();

        Assert.Equal(new[] { "SYSTEM STRUCTURE", "BODY DETAILS", "SIGNALS" }, headings);

        var tree = Assert.Single(view.Descendants(Avalonia + "TreeView"));
        Assert.Equal("ed-tree", (string?)tree.Attribute("Classes"));
        Assert.Equal("{Binding Bodies}", (string?)tree.Attribute("ItemsSource"));

        var bindings = view.Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();
        Assert.Contains("{Binding SearchText}", bindings);
        Assert.Contains("{Binding OnlyWithSignals}", bindings);
        Assert.Contains("{Binding SortByDistance}", bindings);
        Assert.Contains("{Binding IsExpanded, Mode=TwoWay}", bindings);
        AssertTexts(view, "Scan type", "Distance", "Radius", "Temperature", "Star type", "Mass", "Luminosity", "Age",
            "Discovered", "Mapped", "Footfall", "No signals detected");
    }

    [Fact]
    public void Settings_HasTheDesignPages()
    {
        var window = Load("Presentation/Views/Settings/SettingsWindow.axaml");

        Assert.DoesNotContain(window.Descendants(), e => e.Name == Avalonia + "TabControl");

        var nav = window.Descendants(Avalonia + "Button")
            .Where(e => ((string?)e.Attribute("Classes"))?.StartsWith("ed-nav", StringComparison.Ordinal) == true)
            .Select(e => (string?)e.Attribute("Command"))
            .ToArray();
        Assert.Equal(new[] { "{Binding ShowGeneralCommand}", "{Binding ShowVoiceCommand}", "{Binding ShowPluginsCommand}" }, nav);

        var pages = window.Descendants()
            .Select(e => (string?)e.Attribute("IsVisible"))
            .ToArray();
        Assert.Contains("{Binding IsGeneralPage}", pages);
        Assert.Contains("{Binding IsVoicePage}", pages);
        Assert.Contains("{Binding IsPluginsPage}", pages);

        var commands = window.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Contains("{Binding SaveCommand}", commands);
        Assert.Contains("{Binding CancelCommand}", commands);
        Assert.Contains("{Binding OpenFolderCommand}", commands);
        Assert.Contains("{Binding Plugins.InstallFromFileCommand}", commands);

        AssertTexts(window, "JOURNAL & TRACKING", "VOICE PREVIEW", "PLUGINS", "INSTALLED", "AVAILABLE",
            "Enable auto watch log files", "Hide excluded signals", "Automatically install updates on startup",
            "Speak announcements", "Test voice", "Save Changes");
    }

    [Fact]
    public void Settings_GeneralPage_HasBackupAndRestore()
    {
        var window = Load("Presentation/Views/Settings/SettingsWindow.axaml");

        AssertTexts(window, "BACKUP", "Back up...", "Restore...");
        var clicks = window.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Click")).ToArray();
        Assert.Contains("OnBackupClick", clicks);
        Assert.Contains("OnRestoreClick", clicks);
        Assert.Contains(window.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Backup.Result}");
    }

    [Fact]
    public void Journal_HasTheDesignLayout()
    {
        var view = Load("Presentation/Views/Journal/JournalView.axaml");

        AssertTexts(view, "Journal", "Total lines", "Event types", "Current file", "Latest event",
            "#", "EVENT", "TIMESTAMP", "SUMMARY", "Summary", "Metadata", "JSON (event)", "Copy JSON");
        AssertVirtualizedTable(view, "{Binding Entries}");

        // Journal rows have their own style on top of the shared table
        var table = view.Descendants(Avalonia + "ListBox").Single(e => (string?)e.Attribute("ItemsSource") == "{Binding Entries}");
        Assert.Equal("ed-table journal", (string?)table.Attribute("Classes"));
        Assert.Contains(view.Descendants(Avalonia + "Style"), e => (string?)e.Attribute("Selector") == "ListBox.ed-table.journal ListBoxItem");

        var bindings = view.Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();
        Assert.Contains("{Binding SelectedEventType}", bindings);
        Assert.Contains("{Binding SelectedTimeRange}", bindings);
        Assert.Contains("{Binding SelectedSort}", bindings);
        Assert.Contains("{Binding Categories}", bindings);
        Assert.Contains("{Binding SelectPreviousCommand}", bindings);
        Assert.Contains("{Binding SelectNextCommand}", bindings);
    }

    [Fact]
    public void Settings_VoicePage_HasTheVoiceChoicesInOneRow()
    {
        var window = Load("Presentation/Views/Settings/SettingsWindow.axaml");

        var bar = Assert.Single(window.Descendants(Avalonia + "DataTemplate"), e => (string?)e.Attribute(Xaml + "Key") == "VoiceBarTemplate");
        var row = Assert.Single(bar.Descendants(Avalonia + "Grid"), e => (string?)e.Attribute("Classes") == "voice-bar");
        Assert.Equal(6, ((string?)row.Attribute("ColumnDefinitions"))!.Split(',').Length);

        var bindings = row.Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();
        Assert.Contains("{Binding IsEnabled, Mode=TwoWay}", bindings);
        Assert.Contains("{Binding SelectedEngine, Mode=TwoWay}", bindings);
        Assert.Contains("{Binding SelectedVoice, Mode=TwoWay}", bindings);
        Assert.Contains("{Binding Rate, Mode=TwoWay}", bindings);
        Assert.Contains("{Binding Volume, Mode=TwoWay}", bindings);
        Assert.Contains("{Binding TestCommand}", bindings);

        // Shown on the Voice page; the General page keeps the stacked form
        var page = VoicePage(window);
        Assert.Contains(page.Descendants(Avalonia + "ContentControl"), e => (string?)e.Attribute("ContentTemplate") == "{StaticResource VoiceBarTemplate}");
        Assert.DoesNotContain(page.Descendants(Avalonia + "ContentControl"), e => (string?)e.Attribute("ContentTemplate") == "{StaticResource VoiceFormTemplate}");
    }

    [Fact]
    public void Settings_VoicePage_GroupsTheAnnouncementsInCompactRows()
    {
        var page = VoicePage(Load("Presentation/Views/Settings/SettingsWindow.axaml"));

        var groups = Assert.Single(page.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Voice.Groups}");
        var items = Assert.Single(groups.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Items}");

        // Name, switch and test only: the wording is edited on the right
        var row = Assert.Single(items.Elements(Avalonia + "ItemsControl.ItemTemplate").Descendants(Avalonia + "DataTemplate")).Elements().Single();
        Assert.Equal("voice-row", (string?)row.Attribute("Classes"));
        Assert.Equal("{Binding IsVisible}", (string?)row.Attribute("IsVisible"));
        Assert.EndsWith("Voice.SelectTemplateCommand}", (string?)row.Attribute("Command"));
        Assert.Contains(row.Descendants(Avalonia + "ToggleSwitch"), e => (string?)e.Attribute("IsChecked") == "{Binding IsEnabled, Mode=TwoWay}");
        Assert.Contains(row.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Title}");
        Assert.Contains(row.Descendants(Avalonia + "Button"), e => ((string?)e.Attribute("Command"))?.EndsWith("Voice.TestTemplateCommand}", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(row.Descendants(), e => e.Name == Avalonia + "TextBox");
        Assert.DoesNotContain(row.Descendants(), e => ((string?)e.Attribute("Text"))?.Contains("Description", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Settings_VoicePage_SearchesAndFiltersTheAnnouncements()
    {
        var page = VoicePage(Load("Presentation/Views/Settings/SettingsWindow.axaml"));

        Assert.Contains(page.Descendants(Avalonia + "TextBox"), e => (string?)e.Attribute("Text") == "{Binding Voice.SearchText, Mode=TwoWay}");

        var filters = page.Descendants(Avalonia + "Button")
            .Where(e => (string?)e.Attribute("Command") == "{Binding Voice.ShowFilterCommand}")
            .Select(e => (string?)e.Attribute("CommandParameter"))
            .ToArray();
        Assert.Equal(new[] { "All", "Enabled", "Disabled" }, filters);
        Assert.Contains(page.Descendants(), e => (string?)e.Attribute("IsVisible") == "{Binding !Voice.HasMatches}");
    }

    [Fact]
    public void Settings_VoicePage_EditsOnlyTheSelectedAnnouncement()
    {
        var page = VoicePage(Load("Presentation/Views/Settings/SettingsWindow.axaml"));

        var editor = Assert.Single(page.Descendants(Avalonia + "ContentControl"), e => (string?)e.Attribute("Content") == "{Binding Voice.SelectedTemplate}");
        Assert.Single(editor.Descendants(Avalonia + "TextBox"), e =>
            (string?)e.Attribute("Text") == "{Binding Text, Mode=TwoWay}" &&
            (string?)e.Attribute("CaretIndex") == "{Binding CaretIndex, Mode=TwoWay}");
        Assert.Contains(editor.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Description}");
        Assert.Contains(editor.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding ResetCommand}");

        // Clickable chips instead of a "Placeholders: ..." line
        var chips = Assert.Single(editor.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Placeholders}");
        var chip = Assert.Single(chips.Descendants(Avalonia + "Button"));
        Assert.Equal("voice-chip", (string?)chip.Attribute("Classes"));
        Assert.Equal("{Binding Name}", (string?)chip.Attribute("CommandParameter"));
        Assert.EndsWith("InsertPlaceholderCommand}", (string?)chip.Attribute("Command"));
        Assert.DoesNotContain(page.Descendants(), e => ((string?)e.Attribute("Text"))?.Contains("PlaceholdersText", StringComparison.Ordinal) == true);
    }

    private static XElement VoicePage(XElement window) =>
        Assert.Single(window.Descendants(Avalonia + "Grid"), e => (string?)e.Attribute("IsVisible") == "{Binding IsVoicePage}");

    [Fact]
    public void Settings_GeneralPage_CanHidePartialPredictions()
    {
        var window = Load("Presentation/Views/Settings/SettingsWindow.axaml");

        Assert.Contains(window.Descendants(Avalonia + "ToggleSwitch"),
            e => (string?)e.Attribute("IsChecked") == "{Binding HidePartialPredictions, Mode=TwoWay}");
    }

    [Fact]
    public void Theme_ScrollBar_IsAlwaysTheThinBar()
    {
        var theme = Load("Presentation/Styles/Theme.axaml");

        var scrollBar = Assert.Single(theme.Elements(Avalonia + "ControlTheme"),
            e => (string?)e.Attribute(Xaml + "Key") == "{x:Type ScrollBar}");

        // No hover / expanded state, and no arrow buttons to appear on hover
        var selectors = scrollBar.Descendants(Avalonia + "Style").Select(e => (string?)e.Attribute("Selector")).ToArray();
        Assert.Equal(new[] { "^:vertical", "^:horizontal" }, selectors);
        Assert.DoesNotContain(scrollBar.Descendants(), e =>
            ((string?)e.Attribute("Name"))?.Contains("Line", StringComparison.Ordinal) == true);
        Assert.Equal(2, scrollBar.Descendants(Avalonia + "Thumb").Count());
    }

    [Fact]
    public void PageScrollViewers_LeaveAGapBeforeTheScrollBar()
    {
        var pages = Load("Presentation/Styles/Pages.axaml");
        var style = Assert.Single(pages.Elements(Avalonia + "Style"), e => (string?)e.Attribute("Selector") == "ScrollViewer.ed-scroll");
        Assert.Contains(style.Elements(Avalonia + "Setter"), e => (string?)e.Attribute("Property") == "Padding");

        // Every scrolling page list, except the navigation sidebar (no room for the gap there), uses it
        var views = Directory.EnumerateFiles(Path.Combine(ProjectFolder, "Presentation", "Views"), "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith("MainWindow.axaml", StringComparison.Ordinal)
                           && !file.EndsWith("SidebarView.axaml", StringComparison.Ordinal));

        foreach (var file in views)
        {
            var scrollViewers = XDocument.Load(file).Root!.Descendants(Avalonia + "ScrollViewer");
            Assert.All(scrollViewers, e => Assert.Contains("ed-scroll", ((string?)e.Attribute("Classes") ?? string.Empty).Split(' ')));
        }
    }

    [Fact]
    public void Exobiology_HasTheDesignLayout()
    {
        var view = Load("Presentation/Views/Exobiology/ExobiologyView.axaml");

        AssertTexts(view, "Exobiology", "Planets", "Signals", "Species", "Completion", "Status:", "Type:", "Sort:",
            "No collected species for this body.", "No remaining species for this body.");

        var bindings = view.Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();
        Assert.Contains("{Binding SelectedStatus}", bindings);
        Assert.Contains("{Binding SelectedGenus}", bindings);
        Assert.Contains("{Binding SelectedSort}", bindings);

        // Planet picture by type, and the species picture only once its row is open
        var planet = Assert.Single(view.Descendants(Avalonia + "Ellipse"), e => (string?)e.Attribute("Classes") == "ed-planet");
        Assert.Equal("{Binding PlanetKind}", (string?)planet.Attribute("Tag"));
        Assert.Contains(view.Descendants(Avalonia + "Image"),
            e => ((string?)e.Attribute("Source"))?.StartsWith("{Binding ImageId", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(view.Descendants(Avalonia + "Image"),
            e => ((string?)e.Attribute("Source"))?.StartsWith("{Binding BiologyId", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Exobiology_SpeciesOfOneGenus_ShareARow_WithTheRangeOfValues()
    {
        var view = Load("Presentation/Views/Exobiology/ExobiologyView.axaml");

        var group = Assert.Single(view.Descendants(Avalonia + "Border"),
            e => (string?)e.Attribute("Classes") == "bio-row bio-genus");
        var texts = group.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToArray();
        Assert.Contains("{Binding Name}", texts);
        Assert.Contains("{Binding CountText}", texts);
        Assert.Contains("{Binding ValueText, StringFormat='{}{0} Cr'}", texts);

        // The species are only built while the group is open
        var list = Assert.Single(group.Descendants(Avalonia + "ItemsControl"));
        Assert.Equal("{Binding Species}", (string?)list.Attribute("ItemsSource"));
        Assert.Equal("{Binding IsExpanded}", (string?)list.Attribute("IsVisible"));
    }

    [Fact]
    public void Exobiology_Groups_AreCards_LikeTheExobiologyRoute()
    {
        XNamespace icons = "clr-namespace:Material.Icons.Avalonia;assembly=Material.Icons.Avalonia";
        var view = Load("Presentation/Views/Exobiology/ExobiologyView.axaml");

        var cards = view.Descendants(Avalonia + "Border")
            .Where(e => (string?)e.Attribute("Classes") == "bio-group-card")
            .ToArray();
        Assert.Equal(2, cards.Length);

        var groups = new[]
        {
            (Group: "Collected", Title: "COLLECTED", Icon: "FlaskOutline", Empty: "No collected species for this body."),
            (Group: "NotCollected", Title: "NOT COLLECTED", Icon: "AccessPoint", Empty: "No remaining species for this body."),
        };
        foreach (var (card, g) in cards.Zip(groups))
        {
            var expanded = $"{{Binding Is{g.Group}Expanded}}";
            Assert.Equal(expanded, (string?)card.Attribute("Classes.expanded"));

            // The header opens and closes the card, and the page remembers it
            var header = Assert.Single(card.Descendants(Avalonia + "ToggleButton"), e => (string?)e.Attribute("Classes") == "bio-group");
            Assert.Equal(expanded, (string?)header.Attribute("IsChecked"));

            var headerIcons = header.Descendants(icons + "MaterialIcon").ToArray();
            Assert.Equal("bio-chevron", (string?)headerIcons[0].Attribute("Classes"));
            Assert.Equal("ChevronRight", (string?)headerIcons[0].Attribute("Kind"));
            var badge = Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "bio-group-badge");
            Assert.Equal(g.Icon, (string?)Assert.Single(badge.Elements(icons + "MaterialIcon")).Attribute("Kind"));
            Assert.Single(header.Descendants(Avalonia + "Rectangle"), e => (string?)e.Attribute("Classes") == "bio-group-divider");

            Assert.Equal(g.Title, (string?)Assert.Single(header.Descendants(Avalonia + "TextBlock"),
                e => (string?)e.Attribute("Classes") == "bio-group-title").Attribute("Text"));
            Assert.Single(header.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "bio-group-subtitle");
            var pill = Assert.Single(header.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "bio-group-pill");
            Assert.Equal($"{{Binding {g.Group}Summary}}", (string?)pill.Descendants(Avalonia + "TextBlock").Single().Attribute("Text"));

            // The species live in the card, under a divider, shown only while it is open
            var list = Assert.Single(card.Descendants(Avalonia + "ItemsControl"));
            Assert.Equal($"{{Binding {g.Group}Rows}}", (string?)list.Attribute("ItemsSource"));
            var body = list.Parent!;
            Assert.Equal(expanded, (string?)body.Attribute("IsVisible"));
            Assert.Equal("bio-group-separator", (string?)body.Elements().First().Attribute("Classes"));
            Assert.Contains(body.Elements(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == g.Empty);
        }

        // The old bars and the divider between them are gone
        var classes = view.Descendants().Select(e => (string?)e.Attribute("Classes")).ToArray();
        Assert.DoesNotContain("bio-separator", classes);
        Assert.DoesNotContain(classes, c => c?.StartsWith("bio-section", StringComparison.Ordinal) == true);

        // Every part is styled, the chevron turns with the header, and the header stays still when pressed
        var styles = view.Element(Avalonia + "UserControl.Styles")!.Elements(Avalonia + "Style").ToArray();
        var selectors = styles.Select(s => (string?)s.Attribute("Selector")).ToArray();
        foreach (var part in new[] { "Border.bio-group-card", "Border.bio-group-card.expanded", "ToggleButton.bio-group", "Border.bio-group-badge",
                     "Rectangle.bio-group-divider", "TextBlock.bio-group-title", "TextBlock.bio-group-subtitle", "Border.bio-group-pill",
                     "Rectangle.bio-group-separator", "ToggleButton.bio-group:checked materialIcons|MaterialIcon.bio-chevron" })
            Assert.Contains(part, selectors);
        var pressed = Assert.Single(styles, s => (string?)s.Attribute("Selector") == "ToggleButton.bio-group:pressed");
        Assert.Equal("{x:Null}", (string?)Assert.Single(pressed.Elements(Avalonia + "Setter"),
            e => (string?)e.Attribute("Property") == "RenderTransform").Attribute("Value"));
    }

    [Fact]
    public void Evaluator_HasTheDesignLayout()
    {
        var view = Load("Presentation/Views/Evaluator/EvaluatorView.axaml");

        AssertTexts(view, "Evaluator", "Species", "Samples", "Base value", "Total value", "SPAWN RULES",
            "SPECIES", "STATUS", "BASE", "BONUS", "TOTAL");
        AssertVirtualizedTable(view, "{Binding Items}");

        var tabs = view.Descendants(Avalonia + "Button")
            .Where(e => (string?)e.Attribute("Command") == "{Binding ShowFilterCommand}")
            .Select(e => (string?)e.Attribute("CommandParameter"))
            .ToArray();
        Assert.Equal(new[] { "All", "Collected", "In progress" }, tabs);
    }

    [Fact]
    public void Explorer_HasTheDesignLayout()
    {
        var path = Path.Combine(Path.GetDirectoryName(ProjectFolder)!, "Plugins", "ED.Assistant.Plugins.Explorer", "Views", "ExplorerView.axaml");
        var view = XDocument.Load(path).Root!;

        AssertTexts(view, "Explorer", "Bodies", "Total value", "First discoveries", "Top value", "Scan Type",
            "#", "BODY", "SCANNED", "TYPE", "SCAN", "VALUE");
        AssertVirtualizedTable(view, "{Binding Items}");

        var planet = Assert.Single(view.Descendants(Avalonia + "Ellipse"), e => (string?)e.Attribute("Classes") == "ed-planet");
        Assert.Equal("{Binding Kind}", (string?)planet.Attribute("Tag"));

        // The plugin is compiled without the host theme: its brushes are looked up at run time
        Assert.DoesNotContain(view.Descendants().SelectMany(e => e.Attributes()), a => a.Value.Contains("{StaticResource", StringComparison.Ordinal));
        Assert.Contains(view.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding NextPageCommand}");
    }

    [Fact]
    public void Explorer_ValuablePlanet_HasANewBadgeNextToItsName()
    {
        var path = Path.Combine(Path.GetDirectoryName(ProjectFolder)!, "Plugins", "ED.Assistant.Plugins.Explorer", "Views", "ExplorerView.axaml");
        var view = XDocument.Load(path).Root!;

        var badge = Assert.Single(view.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "new-badge");
        Assert.Equal("{Binding IsNew}", (string?)badge.Attribute("IsVisible"));
        Assert.Equal("NEW", (string?)Assert.Single(badge.Elements(Avalonia + "TextBlock")).Attribute("Text"));

        // Right after the name, not at the far end of the column
        var row = badge.Parent!;
        Assert.Equal(Avalonia + "DockPanel", row.Name);
        Assert.Equal("Left", (string?)row.Attribute("HorizontalAlignment"));
        Assert.Contains(row.Elements(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Body}");

        var selectors = view.Descendants(Avalonia + "Style").Select(e => (string?)e.Attribute("Selector")).ToList();
        Assert.Contains("Border.new-badge", selectors);
    }

    [Fact]
    public void Explorer_ValueColor_IsYellowFromAMillion_GreenAboveOneAndAHalf()
    {
        var path = Path.Combine(Path.GetDirectoryName(ProjectFolder)!, "Plugins", "ED.Assistant.Plugins.Explorer", "Views", "ExplorerView.axaml");
        var view = XDocument.Load(path).Root!;

        var value = Assert.Single(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Value}");
        Assert.Equal("{Binding IsHighValue}", (string?)value.Attribute("Classes.high"));
        Assert.Equal("{Binding IsVeryHighValue}", (string?)value.Attribute("Classes.very-high"));
        // The colour depends on the value only: the crowned row and Earth-like worlds are not recoloured
        Assert.Null(value.Attribute("Classes.top"));
        Assert.Null(value.Attribute("Classes.earthlike"));
        Assert.Null(value.Attribute("Classes.waterworld"));
        Assert.Null(value.Attribute("Classes.ammonia"));
        Assert.Null(value.Attribute("Classes.valuable"));

        var styles = view.Descendants(Avalonia + "Style").ToList();
        var selectors = styles.Select(e => (string?)e.Attribute("Selector")).ToList();
        Assert.DoesNotContain(selectors, s => s is not null && (s.Contains(".top") || s.Contains(".earthlike") || s.Contains(".waterworld") || s.Contains(".ammonia")));

        AssertForeground(styles[selectors.IndexOf("TextBlock.value.high")], "#FFD54F");
        AssertForeground(styles[selectors.IndexOf("TextBlock.value.very-high")], "#6BE3A0");

        static void AssertForeground(XElement style, string color)
        {
            var setter = Assert.Single(style.Elements(Avalonia + "Setter"));
            Assert.Equal("Foreground", (string?)setter.Attribute("Property"));
            Assert.Equal(color, (string?)setter.Attribute("Value"));
        }
    }

    public static TheoryData<string> Tables() => new()
    {
        "Presentation/Views/Journal/JournalView.axaml",
        "Presentation/Views/Evaluator/EvaluatorView.axaml",
        "Presentation/Views/ShipLocker/ShipLockerView.axaml",
        "Presentation/Views/Material/MaterialView.axaml",
        "Presentation/Views/Engineers/EngineersView.axaml",
        "Presentation/Views/Gear/GearView.axaml",
        "../Plugins/ED.Assistant.Plugins.Explorer/Views/ExplorerView.axaml"
    };

    [Fact]
    public void Tables_LeaveAGapBeforeTheScrollBar()
    {
        // One place for every table: the shared ed-table style reserves the ed-scroll gap
        var pages = Load("Presentation/Styles/Pages.axaml");
        var style = Assert.Single(pages.Elements(Avalonia + "Style"), e => (string?)e.Attribute("Selector") == "ListBox.ed-table");
        var padding = Assert.Single(style.Elements(Avalonia + "Setter"), e => (string?)e.Attribute("Property") == "Padding");
        Assert.Equal("{StaticResource EdScrollContentPadding}", (string?)padding.Attribute("Value"));
        Assert.True(ScrollGapRight() > 0);
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void Table_HeaderStaysAboveItsCells(string file)
    {
        var view = Load(file);
        var table = Assert.Single(view.Descendants(Avalonia + "ListBox"),
            e => ((string?)e.Attribute("Classes"))?.Split(' ').Contains("ed-table") == true);

        // No view overrides the shared gap
        Assert.Null(table.Attribute("Padding"));

        // Header right margin = gap + row border (1) + row content margin
        var row = Assert.Single(table.Descendants(Avalonia + "DataTemplate")).Element(Avalonia + "Grid")!;
        var columns = (string?)row.Attribute("ColumnDefinitions");
        var header = Assert.Single(table.ElementsBeforeSelf(Avalonia + "Grid"), e => (string?)e.Attribute("ColumnDefinitions") == columns);
        Assert.Equal(ScrollGapRight() + 1 + RightOf(row), RightOf(header));
    }

    private static double ScrollGapRight()
    {
        var gap = Load("Presentation/Styles/Theme.axaml").Elements(Avalonia + "Thickness")
            .Single(e => (string?)e.Attribute(Xaml + "Key") == "EdScrollContentPadding").Value;
        return double.Parse(gap.Split(',')[2], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static double RightOf(XElement element)
        => double.Parse(((string)element.Attribute("Margin")!).Split(',')[2], System.Globalization.CultureInfo.InvariantCulture);

    private static void AssertTexts(XElement root, params string[] texts)
    {
        var shown = root.Descendants(Avalonia + "TextBlock").Select(e => (string?)e.Attribute("Text")).ToHashSet();
        Assert.All(texts, text => Assert.Contains(text, shown));
    }

    // Rows go through a ListBox (virtualized panel, fixed row height), never an ItemsControl in a ScrollViewer
    private static void AssertVirtualizedTable(XElement view, string itemsSource)
    {
        var table = Assert.Single(view.Descendants(Avalonia + "ListBox"), e => (string?)e.Attribute("ItemsSource") == itemsSource);
        // Shared table look; a view may add its own class on top (Journal: "ed-table journal")
        var classes = ((string?)table.Attribute("Classes"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        Assert.Contains("ed-table", classes);
        Assert.Null(table.Element(Avalonia + "ListBox.ItemsPanel"));
        Assert.DoesNotContain(table.Ancestors(), e => e.Name == Avalonia + "ScrollViewer");
    }

    [Fact]
    public void Dashboard_HasTheDesignCards()
    {
        var view = Load("Presentation/Views/Dashboard/DashboardView.axaml");
        var headings = view.Descendants(Avalonia + "TextBlock")
            .Where(e => ((string?)e.Attribute("Classes"))?.StartsWith("ed-heading", StringComparison.Ordinal) == true)
            .Select(e => (string?)e.Attribute("Text"))
            .ToArray();

        Assert.Equal(new[] { "CURRENT SYSTEM", "CMDR PROFILE", "SIGNALS", "RECENT EVENTS", "QUICK ACTIONS" }, headings);

        var root = Assert.Single(view.Elements(Avalonia + "Grid"));
        // Warning, sample distance, route, session and Galnet rows size to content and collapse when hidden
        Assert.Equal("Auto,Auto,Auto,Auto,Auto,253,*,90", (string?)root.Attribute("RowDefinitions"));
    }

    [Fact]
    public void Dashboard_LiveCardsOnlyWhileTheyHaveSomethingToShow()
    {
        var view = Load("Presentation/Views/Dashboard/DashboardView.axaml");
        var root = Assert.Single(view.Elements(Avalonia + "Grid"));

        Border(root, "ed-card sample-distance", "1", "{Binding SampleDistance.IsVisible}");
        var route = Border(root, "ed-card route", "2", "{Binding Route.IsVisible}");
        var session = Border(root, "ed-card session", "3", "{Binding ThisSession.IsVisible}");
        Assert.Equal("{Binding ThisSession.IsAtRisk}", (string?)session.Attribute("Classes.at-risk"));
        var galnet = Border(root, "ed-card galnet", "4", "{Binding HasNews}");
        Assert.Contains(galnet.Descendants(Avalonia + "Button"), e => (string?)e.Attribute("Command") == "{Binding OpenNewsCommand}");
        Assert.Equal("{Binding Route.IsFuelLow}", (string?)route.Attribute("Classes.fuel-low"));

        var stops = Assert.Single(route.Descendants(Avalonia + "ItemsControl"));
        Assert.Equal("{Binding Route.Upcoming}", (string?)stops.Attribute("ItemsSource"));
        Assert.Equal("helpers:RouteStopDisplay",
            (string?)Assert.Single(stops.Descendants(Avalonia + "DataTemplate")).Attribute(Xaml + "DataType"));

        static XElement Border(XElement root, string classes, string row, string visible)
        {
            var border = Assert.Single(root.Elements(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == classes);
            Assert.Equal(row, (string?)border.Attribute("Grid.Row"));
            Assert.Equal(visible, (string?)border.Attribute("IsVisible"));
            return border;
        }
    }

    [Fact]
    public void Engineering_HasItsIcon_PickerAndLists()
    {
        var view = Load("Presentation/Views/Engineering/EngineeringView.axaml");

        Assert.Contains(view.Descendants(Avalonia + "Image"), e => (string?)e.Attribute("Source") == "/Assets/UI/Icons/nav-engineering.png");
        Assert.Equal(NavigationIcons.Engineering, "avares://ED.Assistant/Assets/UI/Icons/nav-engineering.png");

        var sources = view.Descendants(Avalonia + "ItemsControl").Select(e => (string?)e.Attribute("ItemsSource")).ToArray();
        Assert.Equal(new[] { "{Binding Goals}", "{Binding Needs}", "{Binding Trades}" }, sources);

        var commands = view.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Contains("{Binding AddBlueprintCommand}", commands);
        Assert.Contains("{Binding AddExperimentalCommand}", commands);
        Assert.Contains("{Binding ClearGoalsCommand}", commands);
    }

    public static TheoryData<string> Views()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ProjectFolder, "Presentation", "Views"), "*.axaml", SearchOption.AllDirectories)
                     .Order(StringComparer.Ordinal))
            data.Add(Path.GetRelativePath(ProjectFolder, file).Replace('\\', '/'));
        return data;
    }

    /// <summary>
    /// The ed-combo style has a MinWidth of 150: a combo box in a narrower fixed-width grid column
    /// would spill over its neighbour unless it lowers its own MinWidth.
    /// </summary>
    [Theory]
    [MemberData(nameof(Views))]
    public void ComboBoxes_FitTheirFixedWidthColumns(string view)
    {
        const double StyleMinWidth = 150;

        foreach (var combo in Load(view).Descendants(Avalonia + "ComboBox"))
        {
            if (combo.Parent is not { } grid || grid.Name != Avalonia + "Grid" ||
                (string?)grid.Attribute("ColumnDefinitions") is not { } columns)
                continue;

            var column = int.TryParse((string?)combo.Attribute("Grid.Column"), out var index) ? index : 0;
            var widths = columns.Split(',');
            if (column >= widths.Length || !double.TryParse(widths[column], System.Globalization.CultureInfo.InvariantCulture, out var width))
                continue;   // Auto or star: sized to fit

            var minWidth = double.TryParse((string?)combo.Attribute("MinWidth"), System.Globalization.CultureInfo.InvariantCulture, out var own)
                ? own
                : ((string?)combo.Attribute("Classes"))?.Split(' ').Contains("ed-combo") == true ? StyleMinWidth : 0;
            Assert.True(minWidth <= width, $"{view}: a ComboBox needs {minWidth} px in a {width} px column");
        }
    }

    [Theory]
    [InlineData("Presentation/Views/Overlay/OverlayWindow.axaml", "CenterScreen")]
    [InlineData("Presentation/Views/Overlay/ExplorationOverlayWindow.axaml", "Manual")]
    public void OverlayWindows_AreAlwaysOnTop_AndMovedByTheirOwnTitleBar(string path, string startup)
    {
        var window = Load(path);

        // Always above the game: there is no pin to drop it behind
        Assert.Equal("True", (string?)window.Attribute("Topmost"));
        Assert.Equal(startup, (string?)window.Attribute("WindowStartupLocation"));
        Assert.Equal("False", (string?)window.Attribute("ShowInTaskbar"));
        Assert.Equal("Height", (string?)window.Attribute("SizeToContent"));
        Assert.Equal("{Binding Opacity}", (string?)window.Descendants(Avalonia + "Border").First().Attribute("Opacity"));

        // Same look on Windows and Linux: no native buttons or frame, moved and closed by the shared title bar
        Assert.Null(window.Attribute("WindowDecorations"));
        Assert.Equal("True", (string?)window.Attribute("ExtendClientAreaToDecorationsHint"));
        Assert.Equal("{DynamicResource OverlayWindowDecorations}", (string?)window.Attribute("WindowDecorationsTheme"));
        var titleBar = Assert.Single(window.Descendants(), e => e.Name.LocalName == "OverlayTitleBar");
        Assert.Equal("TitleBar", (string?)titleBar.Attribute("WindowDecorationProperties.ElementRole"));
    }

    [Fact]
    public void OverlayTitleBar_DragsFromItsEmptyParts_AndItsButtonsGetClicks()
    {
        var bar = Load("Presentation/Views/Overlay/OverlayTitleBar.axaml");

        // Without a background the empty parts aren't hit: the window could not be moved
        var root = bar.Elements(Avalonia + "Border").Single();
        Assert.Equal("Transparent", (string?)root.Attribute("Background"));

        var buttons = bar.Descendants(Avalonia + "Button").ToArray();
        // Opacity and close: the pin is gone, the windows are always on top
        Assert.Equal(new[] { "{Binding CycleOpacityCommand}", "OnCloseClick" },
            buttons.Select(b => (string?)b.Attribute("Command") ?? (string?)b.Attribute("Click")));
        Assert.DoesNotContain(bar.Descendants(), e => ((string?)e.Attribute("Kind"))?.StartsWith("Pin") == true);
        Assert.All(buttons, b => Assert.Equal("User", (string?)b.Attribute("WindowDecorationProperties.ElementRole")));

        Assert.Contains(bar.Descendants(), e => (string?)e.Attribute("Text") == "{Binding CurrentSystem.BioSignalText}");
        var planets = Assert.Single(bar.Descendants(), e => (string?)e.Attribute("Text") == "{Binding CurrentSystem.PlanetText}");
        Assert.Equal("{Binding CurrentSystem.HasPlanets}", (string?)planets.Parent!.Attribute("IsVisible"));
        // The placeholder before the game is plain text: only real system names are copy links
        Assert.Contains(bar.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{x:Static overlay:OverlaySystemDisplay.WaitingText}");
    }

    [Fact]
    public void OverlayButtons_ShowNoFocusFrame()
    {
        var pages = Load("Presentation/Styles/Pages.axaml");

        // The opacity and pin buttons keep no square frame around their icon after a click
        var style = Assert.Single(pages.Elements(Avalonia + "Style"), e => (string?)e.Attribute("Selector") == "Button.overlay-button");
        Assert.Equal("{x:Null}", SetterValue(style, "FocusAdorner"));

        // Nor take focus at all, by click, by Tab or when the window is activated again
        Assert.Equal("False", SetterValue(style, "Focusable"));
        Assert.Equal("False", SetterValue(style, "IsTabStop"));

        // And the icons inside them neither
        var inner = Assert.Single(pages.Elements(Avalonia + "Style"), e => (string?)e.Attribute("Selector") == "Button.overlay-button :is(Control)");
        Assert.Equal("False", SetterValue(inner, "Focusable"));
        Assert.Equal("{x:Null}", SetterValue(inner, "FocusAdorner"));

        static string? SetterValue(XElement style, string property) =>
            (string?)Assert.Single(style.Elements(Avalonia + "Setter"), e => (string?)e.Attribute("Property") == property).Attribute("Value");
    }

    [Fact]
    public void Overlay_KeepsRouteSamplingPluginsAndSession()
    {
        var window = Load("Presentation/Views/Overlay/OverlayWindow.axaml");

        var sections = window.Descendants().Select(e => (string?)e.Attribute("IsVisible")).OfType<string>().ToArray();
        Assert.Contains("{Binding Route.IsVisible}", sections);
        Assert.Contains("{Binding Sample.IsVisible}", sections);
        Assert.Contains("{Binding Session.IsVisible}", sections);

        // Plugins' blocks (IPluginOverlaySection)
        var plugins = Assert.Single(window.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding PluginSections}");
        Assert.Equal("{Binding HasPluginSections}", (string?)plugins.Attribute("IsVisible"));

        // The planets are the exobiology & explorer popup's
        Assert.DoesNotContain(window.Descendants(), e => ((string?)e.Attribute("ItemsSource"))?.Contains("Exploration") == true);
    }

    [Fact]
    public void ExplorationOverlay_ListsThePlanets_MappingOnlyWithTheExplorerPlugin()
    {
        var window = Load("Presentation/Views/Overlay/ExplorationOverlayWindow.axaml");

        Assert.Equal("{Binding WindowWidth}", (string?)window.Attribute("Width"));
        Assert.Single(window.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Exploration.Rows}");
        Assert.Contains(window.Descendants(), e => (string?)e.Attribute("IsVisible") == "{Binding ShowsMapping}");
        Assert.Contains(window.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Dots}");

        // A valuable planet's value next to its name
        Assert.Contains(window.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding ValueText}");

        // The species still to collect under each planet, by name
        var species = Assert.Single(window.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Species.Items}");
        Assert.Equal("{Binding Species.HasItems}", (string?)species.Attribute("IsVisible"));

        // Coloured by value as on the Exobiology page: the name and the value / distance
        var name = Assert.Single(species.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Name}");
        var detail = Assert.Single(species.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Detail}");
        foreach (var text in new[] { name, detail })
        {
            Assert.Equal("{Binding IsHighValue}", (string?)text.Attribute("Classes.high-value"));
            Assert.Equal("{Binding IsMediumValue}", (string?)text.Attribute("Classes.medium-value"));
        }

        var styles = Load("Presentation/Styles/Pages.axaml");
        var selectors = styles.Descendants(Avalonia + "Style").Select(e => (string?)e.Attribute("Selector")).ToList();
        Assert.Contains(selectors, s => s?.Contains("TextBlock.ed-text.overlay-species-name.high-value") == true);
        Assert.Contains(selectors, s => s?.Contains("TextBlock.ed-text.overlay-species-name.medium-value") == true);

        // An empty popup says what it is for
        var empty = Assert.Single(window.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding EmptyText}");
        Assert.Equal("{Binding !Exploration.HasRows}", (string?)empty.Attribute("IsVisible"));
    }

    [Fact]
    public void Toolbar_TogglesTheExplorationOverlay()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");

        var button = Assert.Single(window.Descendants(Avalonia + "Button"),
            e => (string?)e.Attribute("Command") == "{Binding ToggleExplorationOverlayCommand}");
        Assert.Equal("{Binding IsExplorationOverlayOpen}", (string?)button.Attribute("Classes.active"));
        Assert.Equal("{Binding ExplorationOverlayToolTip}", (string?)button.Attribute("ToolTip.Tip"));
    }

    [Fact]
    public void Toolbar_TogglesTheOverlay()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");

        var button = Assert.Single(window.Descendants(Avalonia + "Button"),
            e => (string?)e.Attribute("Command") == "{Binding ToggleOverlayCommand}");
        Assert.Equal("{Binding IsOverlayOpen}", (string?)button.Attribute("Classes.active"));
        Assert.Equal("/Assets/UI/Icons/toolbar-overlay.png", (string?)button.Descendants(Avalonia + "Image").Single().Attribute("Source"));
    }

    [Fact]
    public void Dashboard_WarningOnlyWhileTheJournalFolderIsMissing()
    {
        var view = Load("Presentation/Views/Dashboard/DashboardView.axaml");

        var warning = Assert.Single(view.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "ed-warning");
        Assert.Equal("{Binding Session.IsJournalFolderMissing}", (string?)warning.Attribute("IsVisible"));

        var commands = warning.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();
        Assert.Equal(new[] { "{Binding Session.OpenSettingsCommand}", "{Binding Session.ChooseJournalFolderCommand}" }, commands);
    }

    [Fact]
    public void Dashboard_QuickActionsUseTheSessionCommands()
    {
        var view = Load("Presentation/Views/Dashboard/DashboardView.axaml");

        var actions = Assert.Single(view.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "ed-card actions");
        var commands = actions.Descendants(Avalonia + "Button").Select(e => (string?)e.Attribute("Command")).ToArray();

        Assert.Equal(new[]
        {
            "{Binding Session.ChooseJournalFolderCommand}",
            "{Binding Session.ToggleAutoWatchCommand}",
            "{Binding Session.ImportCommand}",
            "{Binding Session.RefreshJournalCommand}"
        }, commands);
    }

    private static readonly XNamespace Controls = "using:ED.Assistant.Presentation.Controls";

    [Fact]
    public void SystemNames_AreCopyableEverywhere()
    {
        // Every system name on screen is a click-to-copy link, never a plain TextBlock
        var shown = Directory.EnumerateFiles(ProjectFolder, "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(file => XDocument.Load(file).Root!.Descendants())
            .Where(e => ((string?)e.Attribute("Text"))?.Contains("SystemName}", StringComparison.Ordinal) == true)
            .ToArray();

        Assert.Equal(5, shown.Length); // header, current system card, CMDR profile location, overlay, Powerplay system
        Assert.All(shown, e => Assert.Equal(Controls + "CopyableTextBlock", e.Name));
    }

    [Fact]
    public void MainWindow_HeaderSystemNameTakesTheClick()
    {
        // The header is a native drag region: without role "User" a click would move the window
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var name = Assert.Single(window.Descendants(Controls + "CopyableTextBlock"));

        Assert.Equal("{Binding Summary.SystemName}", (string?)name.Attribute("Text"));
        Assert.Equal("User", (string?)name.Attribute("WindowDecorationProperties.ElementRole"));
    }

    [Fact]
    public void Shell_CopyableTextLooksLikeALink()
    {
        var styles = Load("Presentation/Styles/Shell.axaml").Elements(Avalonia + "Style").ToArray();

        string? Setter(string selector, string property) => styles
            .Single(e => (string?)e.Attribute("Selector") == selector)
            .Elements(Avalonia + "Setter")
            .Where(e => (string?)e.Attribute("Property") == property)
            .Select(e => (string?)e.Attribute("Value"))
            .SingleOrDefault();

        Assert.Equal("Hand", Setter("TextBlock:copyable", "Cursor"));
        Assert.Equal("Transparent", Setter("TextBlock:copyable", "Background"));
        Assert.Equal("Underline", Setter("TextBlock:copyable:pointerover", "TextDecorations"));
        Assert.NotNull(Setter("TextBlock:copyable:copied", "Foreground"));

        // Last in the file, so the text roles can't override the link look
        var selectors = styles.Select(e => (string?)e.Attribute("Selector")).ToArray();
        Assert.Equal(new[] { "TextBlock:copyable", "TextBlock:copyable:pointerover", "TextBlock:copyable:copied" }, selectors[^3..]);
    }

    [Theory]
    [InlineData("Presentation/Views/Shell/MainWindow.axaml")]
    [InlineData("Presentation/Views/Dashboard/DashboardView.axaml")]
    public void CommanderName_IsShownInFull(string view)
    {
        // No ellipsis: a long name scales down inside a Viewbox, short ones keep the design size
        var name = Assert.Single(Load(view).Descendants(Avalonia + "TextBlock"),
            e => ((string?)e.Attribute("Text"))?.Contains("Summary.CommanderName", StringComparison.Ordinal) == true);

        Assert.Equal("None", (string?)name.Attribute("TextTrimming"));

        var box = name.Parent!;
        Assert.Equal(Avalonia + "Viewbox", box.Name);
        Assert.Equal("DownOnly", (string?)box.Attribute("StretchDirection"));
        Assert.Equal("Uniform", (string?)box.Attribute("Stretch"));
    }

    [Fact]
    public void MainWindow_CommanderColumnGrowsWithTheName()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var header = window.Descendants(Avalonia + "Grid").First(e => e.Element(Avalonia + "Grid.ColumnDefinitions") is not null);
        var columns = header.Element(Avalonia + "Grid.ColumnDefinitions")!.Elements(Avalonia + "ColumnDefinition").ToArray();

        Assert.Equal(new[] { "267", "1", "Auto", "1", "Auto", "1", "*", "Auto", "Auto" },
            columns.Select(e => (string?)e.Attribute("Width")).ToArray());
        Assert.Equal("256", (string?)columns[2].Attribute("MinWidth"));
        Assert.NotNull((string?)columns[2].Attribute("MaxWidth"));

        var box = Assert.Single(header.Elements(Avalonia + "Viewbox"),
            e => e.Descendants(Avalonia + "TextBlock").Any(t => ((string?)t.Attribute("Text"))?.Contains("Summary.CommanderName", StringComparison.Ordinal) == true));
        Assert.Equal("2", (string?)box.Attribute("Grid.Column"));
    }

    [Fact]
    public void MainWindow_ShipColumnGrowsWithTheShip()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");
        var header = window.Descendants(Avalonia + "Grid").First(e => e.Element(Avalonia + "Grid.ColumnDefinitions") is not null);
        var ship = header.Element(Avalonia + "Grid.ColumnDefinitions")!.Elements(Avalonia + "ColumnDefinition").ElementAt(4);

        // Design width at least, a long ship or ship name widens it instead of ending in "…"
        Assert.Equal(("Auto", "202"), ((string?)ship.Attribute("Width"), (string?)ship.Attribute("MinWidth")));
        Assert.True(double.TryParse((string?)ship.Attribute("MaxWidth"), System.Globalization.CultureInfo.InvariantCulture, out var max) && max > 202);

        foreach (var binding in new[] { "Summary.Ship}", "Summary.ShipName}" })
        {
            var text = Assert.Single(header.Descendants(Avalonia + "TextBlock"),
                e => ((string?)e.Attribute("Text"))?.EndsWith(binding, StringComparison.Ordinal) == true);
            Assert.Equal("None", (string?)text.Attribute("TextTrimming"));

            // Past MaxWidth the text scales down, so it is never cut
            var box = text.Parent!;
            Assert.Equal(Avalonia + "Viewbox", box.Name);
            Assert.Equal(("4", "DownOnly", "Uniform"),
                ((string?)box.Attribute("Grid.Column"), (string?)box.Attribute("StretchDirection"), (string?)box.Attribute("Stretch")));
        }
    }

    private static XElement Load(string relativePath) => XDocument.Load(Path.Combine(ProjectFolder, relativePath)).Root!;

    private static string FindProjectFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "ED.Assistant");
            if (File.Exists(Path.Combine(project, "ED.Assistant.csproj")))
                return project;
        }

        throw new DirectoryNotFoundException("ED.Assistant project folder not found above the test output folder");
    }
}
