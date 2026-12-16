using System.Globalization;

namespace ED.Assistant.Domain.Hotkeys;

/// <summary>What a global hotkey does.</summary>
public enum HotkeyAction
{
	ToggleOverlay,
	ShowMainWindow,
	StopSpeech,
	RepeatSpeech
}

[Flags]
public enum HotkeyModifiers
{
	None = 0,
	Ctrl = 1,
	Alt = 2,
	Shift = 4,
	/// <summary>Windows key, Super on Linux.</summary>
	Meta = 8
}

/// <summary>
/// A global key combination: modifiers and one letter, digit or function key ("Ctrl+Shift+O",
/// "Alt+F9"). Letters and digits need Ctrl, Alt or Meta, so typing in the game never triggers them.
/// Kept small on purpose: these keys exist on every layout and every platform's hotkey API.
/// </summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, char Key, int FunctionKey)
{
	public static IReadOnlyList<HotkeyAction> Actions { get; } =
		[HotkeyAction.ToggleOverlay, HotkeyAction.ShowMainWindow, HotkeyAction.StopSpeech, HotkeyAction.RepeatSpeech];

	public bool IsFunctionKey => FunctionKey > 0;

	public static string Title(HotkeyAction action) => action switch
	{
		HotkeyAction.ToggleOverlay => "Show or hide the overlay",
		HotkeyAction.ShowMainWindow => "Bring ED Assistant to the front",
		HotkeyAction.StopSpeech => "Stop the voice",
		HotkeyAction.RepeatSpeech => "Repeat the last announcement",
		_ => action.ToString()
	};

	/// <summary>"Ctrl+Shift+O"; null for anything else (blank included).</summary>
	public static HotkeyGesture? Parse(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
			return null;

		var modifiers = HotkeyModifiers.None;
		string? key = null;
		foreach (var raw in text.Split('+'))
		{
			var part = raw.Trim();
			HotkeyModifiers? modifier = part.ToLowerInvariant() switch
			{
				"ctrl" or "control" => HotkeyModifiers.Ctrl,
				"alt" => HotkeyModifiers.Alt,
				"shift" => HotkeyModifiers.Shift,
				"meta" or "win" or "super" => HotkeyModifiers.Meta,
				_ => null
			};

			if (modifier is { } m)
			{
				if (key is not null || modifiers.HasFlag(m))
					return null;
				modifiers |= m;
			}
			else if (key is null && part.Length > 0)
				key = part;
			else
				return null;
		}

		if (key is null)
			return null;

		if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
		{
			// A letter or digit alone (or with Shift) would fire while typing in game chat
			return (modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Meta)) == 0
				? null
				: new HotkeyGesture(modifiers, char.ToUpperInvariant(key[0]), 0);
		}

		return key.Length is 2 or 3 && (key[0] is 'F' or 'f') &&
		       int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 12
			? new HotkeyGesture(modifiers, '\0', number)
			: null;
	}

	public override string ToString()
	{
		var parts = new List<string>(5);
		if (Modifiers.HasFlag(HotkeyModifiers.Ctrl))
			parts.Add("Ctrl");
		if (Modifiers.HasFlag(HotkeyModifiers.Alt))
			parts.Add("Alt");
		if (Modifiers.HasFlag(HotkeyModifiers.Shift))
			parts.Add("Shift");
		if (Modifiers.HasFlag(HotkeyModifiers.Meta))
			parts.Add("Meta");
		parts.Add(IsFunctionKey ? $"F{FunctionKey.ToString(CultureInfo.InvariantCulture)}" : Key.ToString());
		return string.Join("+", parts);
	}

	/// <summary>Windows virtual-key code: 'A'…'Z' and '0'…'9' are their own codes, F1 is 0x70.</summary>
	public int WindowsVirtualKey => IsFunctionKey ? 0x6F + FunctionKey : Key;

	/// <summary>RegisterHotKey's MOD_ALT 1, MOD_CONTROL 2, MOD_SHIFT 4, MOD_WIN 8, plus MOD_NOREPEAT.</summary>
	public uint WindowsModifiers =>
		(Modifiers.HasFlag(HotkeyModifiers.Alt) ? 1u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? 2u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Shift) ? 4u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Meta) ? 8u : 0) |
		0x4000u;

	/// <summary>X11 keysym name for XStringToKeysym: "a", "7", "F9".</summary>
	public string X11KeysymName => IsFunctionKey ? $"F{FunctionKey.ToString(CultureInfo.InvariantCulture)}" : char.ToLowerInvariant(Key).ToString();

	/// <summary>X11 ShiftMask 1, ControlMask 4, Mod1Mask (Alt) 8, Mod4Mask (Super) 64.</summary>
	public uint X11Modifiers =>
		(Modifiers.HasFlag(HotkeyModifiers.Shift) ? 1u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? 4u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Alt) ? 8u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Meta) ? 64u : 0);
}
