using System.Xml.Linq;

namespace ED.Assistant.Tests.Presentation;

/// <summary>
/// Every window uses the OS minimize / maximize / close buttons instead of hand-drawn ones.
/// The main window and Settings keep their custom title bar content, the other dialogs use the plain OS title bar.
/// Checked on the XAML sources, so no UI thread is needed.
/// </summary>
public sealed class NativeWindowDecorationsTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private const string MainWindow = "Shell/MainWindow.axaml";
    private const string SettingsWindow = "Settings/SettingsWindow.axaml";
    private const string ElementRole = "WindowDecorationProperties.ElementRole";

    private static readonly string[] DialogWindows =
    [
        "Import/ImportFolderWindow.axaml",
        "Plugin/PluginSettingsDialogWindow.axaml",
    ];

    private static readonly string[] CustomCaptionIcons = ["WindowMinimize", "WindowMaximize", "WindowRestore", "WindowClose"];

    private static readonly string ViewsFolder = FindViewsFolder();

    public static TheoryData<string> AllWindows()
    {
        var data = new TheoryData<string>();
        foreach (var window in FindWindows())
            data.Add(window);

        return data;
    }

    // Plain strings: enumerating TheoryData itself is ambiguous (it exposes several row types)
    private static IEnumerable<string> FindWindows() =>
        Directory.EnumerateFiles(ViewsFolder, "*Window.axaml", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(ViewsFolder, file).Replace('\\', '/'));

    public static TheoryData<string> Dialogs()
    {
        var data = new TheoryData<string>();
        foreach (var dialog in DialogWindows)
            data.Add(dialog);

        return data;
    }

    [Fact]
    public void AllWindows_FindsEveryKnownWindow()
    {
        var windows = FindWindows().ToArray();

        Assert.Contains(MainWindow, windows);
        Assert.Contains(SettingsWindow, windows);
        Assert.All(DialogWindows, dialog => Assert.Contains(dialog, windows));
    }

    [Theory]
    [MemberData(nameof(AllWindows))]
    public void Window_KeepsNativeDecorations(string relativePath)
    {
        var window = LoadWindow(relativePath);

        var decorations = (string?)window.Attribute("WindowDecorations");
        Assert.True(decorations is null or "Full", $"{relativePath} sets WindowDecorations=\"{decorations}\"");
    }

    [Theory]
    [MemberData(nameof(AllWindows))]
    public void Window_DrawsNoCustomCaptionButtons(string relativePath)
    {
        var window = LoadWindow(relativePath);

        var icons = window.Descendants()
            .Select(element => (string?)element.Attribute("Kind"))
            .OfType<string>();

        Assert.DoesNotContain(icons, kind => CustomCaptionIcons.Contains(kind));
        Assert.Null(window.Descendants().FirstOrDefault(element => element.Attribute("PointerPressed") is not null));
    }

    [Fact]
    public void MainWindow_ExtendsCustomTitleBarUnderNativeCaptionButtons()
    {
        var window = LoadWindow(MainWindow);

        Assert.Equal("True", (string?)window.Attribute("ExtendClientAreaToDecorationsHint"));

        // Native minimize / maximize / close stay (no WindowDecorations="None"),
        // only the OS title text is hidden: our own bar shows the title
        Assert.Equal("{DynamicResource MainWindowDecorations}", (string?)window.Attribute("WindowDecorationsTheme"));

        var theme = Assert.Single(window.Descendants(Avalonia + "ControlTheme"), element => (string?)element.Attribute(Xaml + "Key") == "MainWindowDecorations");
        Assert.Equal("WindowDrawnDecorations", (string?)theme.Attribute("TargetType"));
        Assert.Equal("{StaticResource {x:Type WindowDrawnDecorations}}", (string?)theme.Attribute("BasedOn"));

        // Only the OS title text and the full-screen button are hidden: minimize / maximize / close stay
        var hidden = theme.Elements(Avalonia + "Style")
            .Where(style => style.Elements(Avalonia + "Setter").Any(setter =>
                (string?)setter.Attribute("Property") == "IsVisible" && (string?)setter.Attribute("Value") == "False"))
            .Select(style => (string?)style.Attribute("Selector"))
            .Order()
            .ToArray();

        Assert.Equal(new[]
        {
            "^ /template/ Button#PART_FullScreenButton",
            "^ /template/ Panel#PART_TitleTextPanel > TextBlock",
        }, hidden);

        var titleBar = Assert.Single(window.Descendants(), element => (string?)element.Attribute(ElementRole) == "TitleBar");
        Assert.Contains(titleBar.Descendants(), element => (string?)element.Attribute("Text") == "ED Assistant");
    }

    [Fact]
    public void SettingsWindow_IsModalWithCustomTitleBarUnderNativeCaptionButtons()
    {
        var window = LoadWindow(SettingsWindow);

        Assert.Equal("CenterOwner", (string?)window.Attribute("WindowStartupLocation"));
        Assert.Equal("Settings", (string?)window.Attribute("Title"));
        Assert.Equal("True", (string?)window.Attribute("ExtendClientAreaToDecorationsHint"));
        Assert.Equal("False", (string?)window.Attribute("ShowInTaskbar"));
        // Modal and not in the taskbar: a minimized dialog could not be brought back
        Assert.Equal("False", (string?)window.Attribute("CanMinimize"));
        Assert.Null(window.Attribute("SizeToContent"));
        Assert.NotEqual("Transparent", (string?)window.Attribute("Background"));

        Assert.Equal("{DynamicResource SettingsWindowDecorations}", (string?)window.Attribute("WindowDecorationsTheme"));
        var theme = Assert.Single(window.Descendants(Avalonia + "ControlTheme"), element => (string?)element.Attribute(Xaml + "Key") == "SettingsWindowDecorations");
        Assert.Equal("{StaticResource {x:Type WindowDrawnDecorations}}", (string?)theme.Attribute("BasedOn"));

        var hidden = theme.Elements(Avalonia + "Style")
            .Where(style => style.Elements(Avalonia + "Setter").Any(setter =>
                (string?)setter.Attribute("Property") == "IsVisible" && (string?)setter.Attribute("Value") == "False"))
            .Select(style => (string?)style.Attribute("Selector"))
            .Order()
            .ToArray();

        Assert.Equal(new[]
        {
            "^ /template/ Button#PART_FullScreenButton",
            "^ /template/ Panel#PART_TitleTextPanel > TextBlock",
        }, hidden);

        var titleBar = Assert.Single(window.Descendants(), element => (string?)element.Attribute(ElementRole) == "TitleBar");
        Assert.Contains(titleBar.Descendants(), element => (string?)element.Attribute("Text") == "Settings");
        Assert.Empty(titleBar.Descendants(Avalonia + "Button"));
    }

    [Theory]
    [InlineData(MainWindow, "MainWindowDecorations")]
    [InlineData(SettingsWindow, "SettingsWindowDecorations")]
    public void CustomTitleBarWindow_CaptionButtonsSpanTitleBarHeight(string relativePath, string themeKey)
    {
        var window = LoadWindow(relativePath);
        var theme = Assert.Single(window.Descendants(Avalonia + "ControlTheme"), element => (string?)element.Attribute(Xaml + "Key") == themeKey);

        // Fluent fixes caption buttons at 30 px; clearing the height lets them stretch to the title bar
        var style = Assert.Single(theme.Elements(Avalonia + "Style"),
            element => (string?)element.Attribute("Selector") == "^ /template/ StackPanel#PART_OverlayPanel > Button");
        var setter = Assert.Single(style.Elements(Avalonia + "Setter"));
        Assert.Equal("Height", (string?)setter.Attribute("Property"));
        Assert.Equal("NaN", (string?)setter.Attribute("Value"));

        // Taller than Fluent's 30 px, so the stretched buttons are actually taller
        var titleBarHeight = double.Parse((string)window.Attribute("ExtendClientAreaTitleBarHeightHint")!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(titleBarHeight > 30, $"{relativePath} title bar is only {titleBarHeight} px");
    }

    [Fact]
    public void MainWindow_TitleBarButtonsAreNotDragRegion()
    {
        var titleBar = LoadWindow(MainWindow).Descendants()
            .Single(element => (string?)element.Attribute(ElementRole) == "TitleBar");

        var buttons = titleBar.Descendants(Avalonia + "Button").ToArray();
        Assert.NotEmpty(buttons);

        // A button inside the drag region only gets clicks when an element up to the title bar has the "User" role
        Assert.All(buttons, button => Assert.Contains(
            button.AncestorsAndSelf().TakeWhile(element => element != titleBar),
            element => (string?)element.Attribute(ElementRole) == "User"));
    }

    [Fact]
    public void Linux_DrawsTheCaptionButtonsInTheAppLikeWindows()
    {
        // Without it the window manager adds its own title bar above ours
        var options = ED.Assistant.App.Program.CreateX11Options();

#pragma warning disable AVALONIA_X11_CSD, AVALONIA_X11_FORCE_CSD // experimental in Avalonia 12.1
        Assert.True(options.EnableDrawnDecorations);
        Assert.False(options.ForceDrawnDecorations); // dialogs without a custom title bar keep the WM's
#pragma warning restore AVALONIA_X11_CSD, AVALONIA_X11_FORCE_CSD
        Assert.Equal("ed-assistant", options.WmClass); // matches StartupWMClass in the .desktop files
    }

    [Theory]
    [InlineData(MainWindow, "MainWindowDecorations", new[] { "Maximize", "Minimize" })]
    [InlineData(SettingsWindow, "SettingsWindowDecorations", new[] { "Maximize" })] // minimize stays off there
    public void CustomTitleBarWindow_KeepsCaptionButtonsWhenTheWindowManagerDoesNotAnnounceThem(
        string relativePath, string themeKey, string[] buttons)
    {
        var theme = Assert.Single(LoadWindow(relativePath).Descendants(Avalonia + "ControlTheme"),
            element => (string?)element.Attribute(Xaml + "Key") == themeKey);

        var kept = theme.Elements(Avalonia + "Style")
            .Where(style => style.Elements(Avalonia + "Setter").Any(setter =>
                (string?)setter.Attribute("Property") == "(controls:CaptionButton.AlwaysAvailable)"
                && (string?)setter.Attribute("Value") == "True"))
            .Select(style => (string?)style.Attribute("Selector"))
            .Order();

        Assert.Equal(buttons.Select(button => $"^ /template/ Button#PART_{button}Button"), kept);
    }

    [Fact]
    public void MainWindow_TitleBarLeavesRoomForCaptionButtonsOnLinux()
    {
        var titleBar = LoadWindow(MainWindow).Descendants()
            .Single(element => (string?)element.Attribute(ElementRole) == "TitleBar");

        // Linux gets the default (Windows) margin on the right, macOS keeps its left inset
        Assert.Equal("{OnPlatform '0,0,140,0', macOS='72,0,16,0'}", (string?)titleBar.Elements().First().Attribute("Margin"));

        var divider = Assert.Single(titleBar.Descendants(Avalonia + "Border"),
            element => (string?)element.Attribute("Grid.Column") == "8");
        Assert.Equal("{OnPlatform True, macOS=False}", (string?)divider.Attribute("IsVisible"));
    }

    [Fact]
    public void OverlayTitleBar_LeavesRoomForTheCloseButtonOnLinux()
    {
        var titleBar = XDocument.Load(Path.Combine(ViewsFolder, "Overlay", "OverlayTitleBar.axaml")).Root!;
        var margins = titleBar.Descendants().Select(element => (string?)element.Attribute("Margin")).OfType<string>();

        Assert.Contains("{OnPlatform '0,0,46,0', macOS='72,0,0,0'}", margins);
        Assert.DoesNotContain(margins, margin => margin.Contains("Linux=", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void Dialog_IsNativeModalWindowCenteredOnOwner(string relativePath)
    {
        var window = LoadWindow(relativePath);

        Assert.Equal("CenterOwner", (string?)window.Attribute("WindowStartupLocation"));
        Assert.Equal("WidthAndHeight", (string?)window.Attribute("SizeToContent"));
        Assert.Equal("False", (string?)window.Attribute("CanResize"));
        Assert.Equal("False", (string?)window.Attribute("CanMinimize"));
        Assert.Equal("False", (string?)window.Attribute("CanMaximize"));
        Assert.False(string.IsNullOrWhiteSpace((string?)window.Attribute("Title")), $"{relativePath} has no title for the OS title bar");

        // Plain OS title bar, no transparent full-window overlay
        Assert.Null(window.Attribute("ExtendClientAreaToDecorationsHint"));
        Assert.Null(window.Attribute("TransparencyLevelHint"));
        Assert.NotEqual("Transparent", (string?)window.Attribute("Background"));
    }

    private static XElement LoadWindow(string relativePath)
    {
        var root = XDocument.Load(Path.Combine(ViewsFolder, relativePath)).Root!;
        Assert.Equal(Avalonia + "Window", root.Name);
        return root;
    }

    private static string FindViewsFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var views = Path.Combine(dir.FullName, "ED.Assistant", "Presentation", "Views");
            if (Directory.Exists(views))
                return views;
        }

        throw new DirectoryNotFoundException("ED.Assistant/Presentation/Views not found above the test output folder");
    }
}
