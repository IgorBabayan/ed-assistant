using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Tests.Hotkeys;

/// <summary>Global hotkey combinations: what can be set, and their codes on each platform.</summary>
public sealed class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Shift+O", "Ctrl+Shift+O")]
    [InlineData("shift + ctrl + o", "Ctrl+Shift+O")]       // any order and case, written one way
    [InlineData("Alt+7", "Alt+7")]
    [InlineData("Win+M", "Meta+M")]
    [InlineData("Super+Alt+K", "Alt+Meta+K")]
    [InlineData("F9", "F9")]                               // function keys need no modifier
    [InlineData("Shift+F12", "Shift+F12")]
    [InlineData("control+f1", "Ctrl+F1")]
    public void Parse(string text, string canonical) => Assert.Equal(canonical, HotkeyGesture.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("O")]              // a letter alone fires while typing
    [InlineData("Shift+O")]        // so does Shift with one
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Ctrl+O")]
    [InlineData("Ctrl+O+P")]
    [InlineData("Ctrl+F13")]
    [InlineData("Cmd+O")]          // no macOS key names
    [InlineData("Option+O")]
    [InlineData("Ctrl+F0")]
    [InlineData("Ctrl+Space")]
    [InlineData("Ctrl+ö")]
    [InlineData("O+Ctrl")]         // the key comes last
    public void NotAHotkey(string? text) => Assert.Null(HotkeyGesture.Parse(text));

    [Fact]
    public void WindowsCodes()
    {
        var gesture = HotkeyGesture.Parse("Ctrl+Shift+O")!;
        Assert.Equal('O', gesture.WindowsVirtualKey);
        Assert.Equal(2u | 4u | 0x4000u, gesture.WindowsModifiers);   // MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT

        Assert.Equal(0x70, HotkeyGesture.Parse("F1")!.WindowsVirtualKey);
        Assert.Equal(0x7B, HotkeyGesture.Parse("F12")!.WindowsVirtualKey);
        Assert.Equal('7', HotkeyGesture.Parse("Alt+7")!.WindowsVirtualKey);
        Assert.Equal(1u | 8u | 0x4000u, HotkeyGesture.Parse("Alt+Meta+K")!.WindowsModifiers);
    }

    [Fact]
    public void X11Codes()
    {
        var gesture = HotkeyGesture.Parse("Ctrl+Alt+Meta+Shift+O")!;
        Assert.Equal("o", gesture.X11KeysymName);
        Assert.Equal(1u | 4u | 8u | 64u, gesture.X11Modifiers);
        Assert.Equal("F9", HotkeyGesture.Parse("F9")!.X11KeysymName);
    }

    [Fact]
    public void EveryActionHasATitle() =>
        Assert.All(HotkeyGesture.Actions, a => Assert.NotEqual(a.ToString(), HotkeyGesture.Title(a)));

    [Fact]
    public void RepeatTheLastAnnouncement_CanHaveAHotkey()
    {
        Assert.Equal(HotkeyAction.RepeatSpeech, HotkeyGesture.Actions[^1]);
        Assert.Equal("Repeat the last announcement", HotkeyGesture.Title(HotkeyAction.RepeatSpeech));
    }
}
