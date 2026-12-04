using Avalonia.Input;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Presentation.Controls;

/// <summary>
/// A text box that records the key combination pressed in it ("Ctrl+Shift+O") instead of typing.
/// Backspace or Delete clears it; Tab still moves on.
/// </summary>
public sealed class HotkeyBox : TextBox
{
	protected override Type StyleKeyOverride => typeof(TextBox);

	protected override void OnKeyDown(KeyEventArgs e)
	{
		switch (e.Key)
		{
			case Key.Tab:
			case Key.Escape:
				base.OnKeyDown(e);
				return;
			case Key.Back:
			case Key.Delete:
				SetCurrentValue(TextProperty, string.Empty);
				e.Handled = true;
				return;
		}

		// A modifier alone waits for the key; anything else not usable is ignored
		if (Describe(e.Key, e.KeyModifiers) is { } text)
			SetCurrentValue(TextProperty, text);
		e.Handled = true;
	}

	// Nothing is typed: the text is the combination pressed
	protected override void OnTextInput(TextInputEventArgs e) => e.Handled = true;

	/// <summary>"Ctrl+Shift+O" for a usable combination, null otherwise.</summary>
	public static string? Describe(Key key, KeyModifiers modifiers)
	{
		string? name = key switch
		{
			>= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
			>= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
			>= Key.NumPad0 and <= Key.NumPad9 => ((char)('0' + (key - Key.NumPad0))).ToString(),
			>= Key.F1 and <= Key.F12 => $"F{key - Key.F1 + 1}",
			_ => null
		};
		if (name is null)
			return null;

		var parts = new List<string>(5);
		if (modifiers.HasFlag(KeyModifiers.Control))
			parts.Add("Ctrl");
		if (modifiers.HasFlag(KeyModifiers.Alt))
			parts.Add("Alt");
		if (modifiers.HasFlag(KeyModifiers.Shift))
			parts.Add("Shift");
		if (modifiers.HasFlag(KeyModifiers.Meta))
			parts.Add("Meta");
		parts.Add(name);

		return HotkeyGesture.Parse(string.Join("+", parts))?.ToString();
	}
}
