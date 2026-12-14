using System.Runtime.InteropServices;
using ED.Assistant.Application.Overlay;

namespace ED.Assistant.Tests.Overlay;

/// <summary>A click on an overlay never takes the focus from the game (Windows and X11).</summary>
public sealed class WindowNoActivateTests
{
    [Fact]
    public void WindowsStyle_AddsNoActivate_AndKeepsTheOtherFlags()
    {
        const uint others = 0x00040000 | 0x00080000 | 0x00000020;   // app window, layered, click-through
        var style = WindowNoActivate.ExStyle(others);

        Assert.Equal(others | WindowNoActivate.WsExNoActivate, style);
        // Applied again (Avalonia's style updates): unchanged
        Assert.Equal(style, WindowNoActivate.ExStyle(style));
    }

    [Fact]
    public void WindowStyle_ClickThroughOnAndOff_KeepsNoActivate()
    {
        var style = (long)WindowNoActivate.ExStyle(0);
        var on = WindowClickThrough.Style(style, clickThrough: true, keepLayered: false);
        var off = WindowClickThrough.Style(on, clickThrough: false, keepLayered: false);

        Assert.Equal(WindowNoActivate.WsExNoActivate, (uint)(off & WindowNoActivate.WsExNoActivate));
    }

    [Fact]
    public void X11Hints_TakeNoInput_AndKeepTheOtherHints()
    {
        const long iconHint = 1L << 2, groupHint = 1L << 6;
        var hints = new WindowNoActivate.XWmHints
        {
            Flags = (nint)(iconHint | groupHint), Input = 1, IconPixmap = 42, WindowGroup = 7,
        };

        var next = WindowNoActivate.WithoutInput(hints);

        Assert.Equal(iconHint | groupHint | WindowNoActivate.XInputHint, next.Flags);
        Assert.Equal(0, next.Input);
        Assert.Equal((42, 7), ((int)next.IconPixmap, (int)next.WindowGroup));

        // No hints yet (a fresh window): only the input hint
        Assert.Equal(new WindowNoActivate.XWmHints { Flags = (nint)WindowNoActivate.XInputHint },
            WindowNoActivate.WithoutInput(default));
    }

    [Fact]
    public void X11Hints_HaveXlibsLayout()
    {
        // long, Bool, int, Pixmap, Window, int, int, Pixmap, XID
        var size = Marshal.SizeOf<WindowNoActivate.XWmHints>();
        Assert.Equal(IntPtr.Size == 8 ? 56 : 36, size);
        Assert.Equal(IntPtr.Size, (int)Marshal.OffsetOf<WindowNoActivate.XWmHints>(nameof(WindowNoActivate.XWmHints.Input)));
    }

    [Fact]
    public void OverlayWindows_AreMadeNonActivating_BeforeTheyAreShown()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "ED.Assistant/Application/Overlay/OverlayWindowService.cs"));
        var apply = source.IndexOf("WindowNoActivate.Apply(window);", StringComparison.Ordinal);
        var show = source.IndexOf("window.Show();", StringComparison.Ordinal);

        Assert.True(apply >= 0 && apply < show, "WindowNoActivate.Apply must run before window.Show()");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "ED.Assistant")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }
}
