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
	/// <summary>Windows key, Super on Linux, Command on macOS.</summary>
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
				"alt" or "option" => HotkeyModifiers.Alt,
				"shift" => HotkeyModifiers.Shift,
				"meta" or "win" or "super" or "cmd" or "command" => HotkeyModifiers.Meta,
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

	/// <summary>Carbon cmdKey 256, shiftKey 512, optionKey 2048, controlKey 4096.</summary>
	public uint MacModifiers =>
		(Modifiers.HasFlag(HotkeyModifiers.Meta) ? 256u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Shift) ? 512u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Alt) ? 2048u : 0) |
		(Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? 4096u : 0);

	/// <summary>macOS virtual key code (kVK_ANSI_*, kVK_F*), by key position on an ANSI keyboard.</summary>
	public uint MacKeyCode => IsFunctionKey ? MacFunctionKeys[FunctionKey - 1] : MacKeys[Key];

	private static readonly uint[] MacFunctionKeys = [0x7A, 0x78, 0x63, 0x76, 0x60, 0x61, 0x62, 0x64, 0x65, 0x6D, 0x67, 0x6F];

	private static readonly Dictionary<char, uint> MacKeys = new()
	{
		['A'] = 0x00, ['S'] = 0x01, ['D'] = 0x02, ['F'] = 0x03, ['H'] = 0x04, ['G'] = 0x05, ['Z'] = 0x06, ['X'] = 0x07,
		['C'] = 0x08, ['V'] = 0x09, ['B'] = 0x0B, ['Q'] = 0x0C, ['W'] = 0x0D, ['E'] = 0x0E, ['R'] = 0x0F, ['Y'] = 0x10,
		['T'] = 0x11, ['1'] = 0x12, ['2'] = 0x13, ['3'] = 0x14, ['4'] = 0x15, ['6'] = 0x16, ['5'] = 0x17, ['9'] = 0x19,
		['7'] = 0x1A, ['8'] = 0x1C, ['0'] = 0x1D, ['O'] = 0x1F, ['U'] = 0x20, ['I'] = 0x22, ['P'] = 0x23, ['L'] = 0x25,
		['J'] = 0x26, ['K'] = 0x28, ['N'] = 0x2D, ['M'] = 0x2E
	};
}
