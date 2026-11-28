using System.Xml.Linq;

namespace ED.Assistant.Tests.Presentation;

/// <summary>
/// Every window uses the OS title bar and its native minimize / maximize / close buttons
/// instead of hand-drawn ones. Checked on the XAML sources, so no UI thread is needed.
/// </summary>
public sealed class NativeWindowDecorationsTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private static readonly string[] DialogWindows =
    [
        "Settings/SettingsWindow.axaml",
        "Import/ImportFolderWindow.axaml",
        "Plugin/PluginSettingsDialogWindow.axaml",
    ];

    private static readonly string[] CustomCaptionIcons = ["WindowMinimize", "WindowMaximize", "WindowRestore", "WindowClose"];

    private static readonly string ViewsFolder = FindViewsFolder();

    public static TheoryData<string> AllWindows()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(ViewsFolder, "*Window.axaml", SearchOption.AllDirectories))
            data.Add(Path.GetRelativePath(ViewsFolder, file).Replace('\\', '/'));

        return data;
    }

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
        var windows = AllWindows().Select(row => (string)row[0]).ToArray();

        Assert.Contains("Shell/MainWindow.axaml", windows);
        Assert.All(DialogWindows, dialog => Assert.Contains(dialog, windows));
    }

    [Theory]
    [MemberData(nameof(AllWindows))]
    public void Window_KeepsNativeDecorations(string relativePath)
    {
        var window = LoadWindow(relativePath);

        var decorations = (string?)window.Attribute("WindowDecorations");
        Assert.True(decorations is null or "Full", $"{relativePath} sets WindowDecorations=\"{decorations}\"");
        Assert.Null(window.Attribute("ExtendClientAreaToDecorationsHint"));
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

        // The transparent full-window overlay is gone with the custom chrome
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
