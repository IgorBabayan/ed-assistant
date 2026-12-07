using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace ED.Assistant.Plugins.ExobiologyRoute.Views;

/// <summary>
/// A system name that copies itself on a left click, to paste into the galaxy map. It sets the
/// host theme's <c>:copyable</c> / <c>:copied</c> pseudo-classes, so it looks like the host's own
/// copyable names (hand cursor, underline on hover, accent flash once copied).
/// </summary>
public sealed class CopyableText : TextBlock
{
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromSeconds(1.2);

    private IDisposable? _copiedReset;

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextProperty)
            PseudoClasses.Set(":copyable", !string.IsNullOrWhiteSpace(Text));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (PseudoClasses.Contains(":copyable") && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            e.Handled = true;
    }

    protected override async void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);

        if (e.InitialPressMouseButton != MouseButton.Left
            || string.IsNullOrWhiteSpace(Text)
            || !new Rect(Bounds.Size).Contains(e.GetPosition(this)))
            return;

        e.Handled = true;

        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
                return;

            await clipboard.SetTextAsync(Text.Trim());
            _copiedReset?.Dispose();
            PseudoClasses.Set(":copied", true);
            _copiedReset = DispatcherTimer.RunOnce(ResetCopied, CopiedFeedback);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Exobiology route: copying \"{Text}\" failed: {ex.Message}");
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ResetCopied();
    }

    private void ResetCopied()
    {
        _copiedReset?.Dispose();
        _copiedReset = null;
        PseudoClasses.Set(":copied", false);
    }
}
