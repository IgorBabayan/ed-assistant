using Avalonia.Controls;
using ED.Assistant.Presentation.Controls;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Minimize / maximize on Linux window managers that don't announce these actions (Hyprland, i3).</summary>
public sealed class CaptionButtonTests
{
    [Fact]
    public void AlwaysAvailable_ShowsAndEnablesAButtonAvaloniaTurnedOff()
    {
        var button = new Button { IsVisible = false, IsEnabled = false };

        CaptionButton.SetAlwaysAvailable(button, true);

        Assert.True(CaptionButton.GetAlwaysAvailable(button));
        Assert.True(button.IsVisible);
        Assert.True(button.IsEnabled);
    }

    [Fact]
    public void AlwaysAvailable_SurvivesAvaloniaDisablingTheButtonAgain()
    {
        var button = new Button();
        CaptionButton.SetAlwaysAvailable(button, true);

        // What WindowDrawnDecorations does on every window state change
        button.IsEnabled = false;

        Assert.True(button.IsEnabled);
    }

    [Fact]
    public void WithoutAlwaysAvailable_TheButtonIsLeftAlone()
    {
        var button = new Button { IsVisible = false, IsEnabled = false };

        Assert.False(CaptionButton.GetAlwaysAvailable(button));
        Assert.False(button.IsVisible);
        Assert.False(button.IsEnabled);
    }
}
