using System.Diagnostics;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace ED.Assistant.Presentation.Controls;

/// <summary>
/// A text that copies itself to the clipboard on a left click (system names, ready to paste
/// into the galaxy map). Styled as a plain <see cref="TextBlock"/>, so the "ed-text" roles apply;
/// the link look (hand cursor, underline on hover, "copied" flash) lives in Shell.axaml under
/// the <c>:copyable</c> and <c>:copied</c> pseudo-classes.
/// </summary>
public class CopyableTextBlock : TextBlock
{
	public const string CopyablePseudoClass = ":copyable";
	public const string CopiedPseudoClass = ":copied";

	private static readonly TimeSpan CopiedFeedback = TimeSpan.FromSeconds(1.2);

	private IDisposable? _copiedReset;

	protected override Type StyleKeyOverride => typeof(TextBlock);

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);

		if (change.Property == TextProperty)
			PseudoClasses.Set(CopyablePseudoClass, ClipboardText.IsCopyable(Text));
	}

	protected override void OnPointerPressed(PointerPressedEventArgs e)
	{
		base.OnPointerPressed(e);

		// Keep the press for ourselves: no list selection or drag starts under a copy click
		if (PseudoClasses.Contains(CopyablePseudoClass) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
			e.Handled = true;
	}

	protected override async void OnPointerReleased(PointerReleasedEventArgs e)
	{
		base.OnPointerReleased(e);

		if (e.InitialPressMouseButton != MouseButton.Left
		    || !PseudoClasses.Contains(CopyablePseudoClass)
		    || !new Rect(Bounds.Size).Contains(e.GetPosition(this)))
			return;

		e.Handled = true;

		try
		{
			if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
				return;

			if (await ClipboardText.TryCopyAsync(Text, text => clipboard.SetTextAsync(text)))
				ShowCopied();
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Copying \"{Text}\" failed: {ex.Message}");
		}
	}

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		base.OnDetachedFromVisualTree(e);
		ResetCopied();
	}

	private void ShowCopied()
	{
		_copiedReset?.Dispose();
		PseudoClasses.Set(CopiedPseudoClass, true);
		_copiedReset = DispatcherTimer.RunOnce(ResetCopied, CopiedFeedback);
	}

	private void ResetCopied()
	{
		_copiedReset?.Dispose();
		_copiedReset = null;
		PseudoClasses.Set(CopiedPseudoClass, false);
	}
}
