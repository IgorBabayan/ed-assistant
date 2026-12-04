using Avalonia.Input;
using ED.Assistant.Presentation.Controls;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Settings → General → Hotkeys: what is shown, checked and saved.</summary>
public sealed class HotkeysSettingsTests
{
    [Fact]
    public void Load_ShowsTheSavedHotkeys()
    {
        var page = new HotkeysSettingsViewModel();

        page.Load(new Dictionary<string, string> { ["ToggleOverlay"] = "ctrl+shift+o" });

        Assert.Equal("Ctrl+Shift+O", page.Rows[0].Gesture);
        Assert.Equal(string.Empty, page.Rows[1].Gesture);
        Assert.Equal("Show or hide the overlay", page.Rows[0].Title);
    }

    [Fact]
    public void Build_KeepsOnlyTheSetOnes()
    {
        var page = new HotkeysSettingsViewModel();
        page.Rows[0].Gesture = "Ctrl+Shift+O";
        page.Rows[2].Gesture = "F9";

        Assert.Equal(new Dictionary<string, string> { ["ToggleOverlay"] = "Ctrl+Shift+O", ["StopSpeech"] = "F9" }, page.Build());
        Assert.Null(page.Validate());
    }

    [Fact]
    public void Validate_MarksBadAndRepeatedHotkeys()
    {
        var page = new HotkeysSettingsViewModel();
        page.Rows[0].Gesture = "Shift+O";
        page.Rows[1].Gesture = "F9";
        page.Rows[2].Gesture = "f9";

        Assert.NotNull(page.Validate());
        Assert.True(page.Rows[0].HasProblem);
        Assert.False(page.Rows[1].HasProblem);
        Assert.Contains("Also set for", page.Rows[2].Problem);

        page.Rows[0].ClearCommand.Execute(null);
        Assert.False(page.Rows[0].HasProblem);   // a change clears the mark
    }

    [Theory]
    [InlineData(Key.O, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+O")]
    [InlineData(Key.D7, KeyModifiers.Alt, "Alt+7")]
    [InlineData(Key.NumPad3, KeyModifiers.Control, "Ctrl+3")]
    [InlineData(Key.F9, KeyModifiers.None, "F9")]
    [InlineData(Key.O, KeyModifiers.None, null)]
    [InlineData(Key.LeftCtrl, KeyModifiers.Control, null)]
    [InlineData(Key.Space, KeyModifiers.Control, null)]
    public void HotkeyBox_RecordsWhatIsPressed(Key key, KeyModifiers modifiers, string? text) =>
        Assert.Equal(text, HotkeyBox.Describe(key, modifiers));
}
