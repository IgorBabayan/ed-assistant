using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace ED.Assistant.Presentation.Controls;

/// <summary>
/// Keeps a minimize / maximize button of the Avalonia-drawn title bar shown and clickable on Linux.
/// Avalonia hides and disables them unless the window manager lists _NET_WM_ACTION_MINIMIZE / _MAXIMIZE_*
/// in _NET_SUPPORTED. Several (Hyprland, i3) leave these out although they take the requests.
/// Set it only on buttons whose action the window allows: it also overrides CanMinimize / CanMaximize.
/// </summary>
public static class CaptionButton
{
    public static readonly AttachedProperty<bool> AlwaysAvailableProperty =
        AvaloniaProperty.RegisterAttached<Button, bool>("AlwaysAvailable", typeof(CaptionButton));

    static CaptionButton() =>
        AlwaysAvailableProperty.Changed.AddClassHandler<Button>(static (button, change) =>
        {
            if (change.GetNewValue<bool>())
                MakeAvailable(button);
        });

    public static bool GetAlwaysAvailable(Button button) => button.GetValue(AlwaysAvailableProperty);

    public static void SetAlwaysAvailable(Button button, bool value) => button.SetValue(AlwaysAvailableProperty, value);

    // Animation priority: Avalonia sets IsEnabled as a local value again on every window state change,
    // and the theme hides the button with a style trigger; both rank below it
    private static void MakeAvailable(Button button)
    {
        button.SetValue(Visual.IsVisibleProperty, true, BindingPriority.Animation);
        button.SetValue(InputElement.IsEnabledProperty, true, BindingPriority.Animation);
    }
}
