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
        Assert.DoesNotContain(styles, source => source!.EndsWith("Dock.axaml", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(ProjectFolder, "Presentation", "Styles", "Dock.axaml")));
    }

    [Fact]
    public void MainWindow_HasTheDesignFrame()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");

        Assert.Equal("1648", (string?)window.Attribute("Width"));
        Assert.Equal("928", (string?)window.Attribute("Height"));

        var root = Assert.Single(window.Elements(Avalonia + "Grid"));
        Assert.Equal("73,1,*,52", (string?)root.Attribute("RowDefinitions"));

        var body = root.Elements(Avalonia + "Grid").Single(e => (string?)e.Attribute("Grid.Row") == "2");
        Assert.Equal("207,1,*", (string?)body.Attribute("ColumnDefinitions"));
    }

    [Fact]
    public void MainWindow_SidebarReplacesTheDock()
    {
        var window = Load("Presentation/Views/Shell/MainWindow.axaml");

        Assert.DoesNotContain(window.Descendants(), e => ((string?)e.Attribute("Classes"))?.Contains("dock") == true);
        Assert.Contains(window.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding NavigationItems}");

        var navButtons = window.Descendants(Avalonia + "Button").Where(e => (string?)e.Attribute("Classes") == "ed-nav").ToArray();
        Assert.Equal(2, navButtons.Length); // the page template and Settings
        Assert.Contains(navButtons, button => (string?)button.Attribute("Command") == "{Binding SettingsCommand}");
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
        Assert.Equal("Auto,253,*,90", (string?)root.Attribute("RowDefinitions"));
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
