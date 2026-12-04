using ED.Assistant.Application.Hotkeys;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>One hotkey of Settings → General: what it does and the keys, typed or pressed.</summary>
public sealed partial class HotkeyRowViewModel(HotkeyAction action) : ObservableObject
{
	public HotkeyAction Action { get; } = action;

	public string Title { get; } = HotkeyGesture.Title(action);

	/// <summary>"Ctrl+Shift+O"; empty for none.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProblem))]
	public partial string Gesture { get; set; } = string.Empty;

	/// <summary>Why the saved one doesn't work, or why the typed one can't be saved.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProblem))]
	public partial string? Problem { get; set; }

	public bool HasProblem => !string.IsNullOrEmpty(Problem);

	partial void OnGestureChanged(string value) => Problem = null;

	[RelayCommand]
	private void Clear() => Gesture = string.Empty;
}

/// <summary>Settings → General → Hotkeys: keys that work while the game has focus.</summary>
public sealed partial class HotkeysSettingsViewModel : ObservableObject
{
	private readonly HotkeyService? _service;

	public IReadOnlyList<HotkeyRowViewModel> Rows { get; } = [.. HotkeyGesture.Actions.Select(a => new HotkeyRowViewModel(a))];

	/// <summary>What this system allows, when it isn't everything.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasLimitation))]
	public partial string? Limitation { get; private set; }

	public bool HasLimitation => !string.IsNullOrEmpty(Limitation);

	public HotkeysSettingsViewModel(HotkeyService? service = null) => _service = service;

	/// <summary>Fills the rows from the saved hotkeys, with why a saved one doesn't work.</summary>
	public void Load(IReadOnlyDictionary<string, string>? hotkeys)
	{
		var statuses = _service?.Statuses;
		foreach (var row in Rows)
		{
			var saved = hotkeys?.GetValueOrDefault(row.Action.ToString()) ?? string.Empty;
			row.Gesture = HotkeyGesture.Parse(saved)?.ToString() ?? saved;
			row.Problem = statuses?.FirstOrDefault(s => s.Action == row.Action)?.Problem;
		}
		Limitation = _service?.Limitation;
	}

	/// <summary>Marks the rows that can't be saved; null when all can.</summary>
	public string? Validate()
	{
		string? error = null;
		var used = new Dictionary<string, HotkeyRowViewModel>();
		foreach (var row in Rows)
		{
			if (string.IsNullOrWhiteSpace(row.Gesture))
				continue;

			if (HotkeyGesture.Parse(row.Gesture) is not { } gesture)
			{
				row.Problem = "Not a hotkey: use Ctrl, Alt or Meta with a letter or digit, or F1–F12.";
				error ??= $"\"{row.Gesture}\" isn't a hotkey.";
			}
			else if (used.TryGetValue(gesture.ToString(), out var other))
			{
				row.Problem = $"Also set for \"{other.Title}\".";
				error ??= $"{gesture} is set twice.";
			}
			else
				used[gesture.ToString()] = row;
		}
		return error;
	}

	/// <summary>Action name → gesture, only the ones set.</summary>
	public Dictionary<string, string> Build() =>
		Rows.Select(r => (r.Action, Gesture: HotkeyGesture.Parse(r.Gesture)))
			.Where(r => r.Gesture is not null)
			.ToDictionary(r => r.Action.ToString(), r => r.Gesture!.ToString());
}
