using System.Diagnostics;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>Carries out a hotkey's action; called on any thread.</summary>
public interface IHotkeyActions
{
	void Run(HotkeyAction action);
}

/// <summary>A hotkey as Settings shows it: set or not, and whether it works.</summary>
/// <param name="Problem">Why it doesn't work: not a hotkey, taken by another app, not possible here.</param>
public sealed record HotkeyStatus(HotkeyAction Action, HotkeyGesture? Gesture, bool IsActive, string? Problem);

/// <summary>
/// Registers the global hotkeys set in Settings and runs their actions. Nothing is started while
/// none is set: no thread, no OS hooks. Re-registers when Settings are saved with other hotkeys.
/// </summary>
public sealed class HotkeyService : IDisposable
{
	private readonly Func<IGlobalHotkeys> _create;
	private readonly IHotkeyActions _actions;
	private readonly ISettingsStorage? _storage;
	private readonly Func<Dictionary<string, string>> _load;
	private readonly SemaphoreSlim _gate = new(1, 1);

	private IGlobalHotkeys? _hotkeys;
	private string? _applied;
	private volatile IReadOnlyList<HotkeyStatus> _statuses = [.. HotkeyGesture.Actions.Select(a => new HotkeyStatus(a, null, false, null))];

	public HotkeyService(IHotkeyActions actions, ISettingsStorage storage, IPathFinder paths)
		: this(GlobalHotkeys.Create, actions, () => storage.Load(paths.GetConfigPath()).Hotkeys)
	{
		_storage = storage;
		_storage.SettingsSaved += OnSettingsSaved;
	}

	internal HotkeyService(Func<IGlobalHotkeys> create, IHotkeyActions actions, Func<Dictionary<string, string>> load)
	{
		_create = create;
		_actions = actions;
		_load = load;
	}

	/// <summary>One per action, in <see cref="HotkeyGesture.Actions"/> order.</summary>
	public IReadOnlyList<HotkeyStatus> Statuses => _statuses;

	/// <summary>Why hotkeys can't fully work on this system; null when they can (or none is set yet).</summary>
	public string? Limitation => _hotkeys?.Limitation;

	/// <summary>Raised after the hotkeys were (re)registered.</summary>
	public event EventHandler? Changed;

	public Task StartAsync()
	{
		Dictionary<string, string> hotkeys;
		try
		{
			hotkeys = _load();
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Hotkeys: settings not read: {ex.Message}");
			return Task.CompletedTask;
		}
		return ApplyAsync(hotkeys);
	}

	public void Dispose()
	{
		if (_storage is not null)
			_storage.SettingsSaved -= OnSettingsSaved;
		if (_hotkeys is not null)
			_hotkeys.Pressed -= OnPressed;
		_hotkeys?.Dispose();
	}

	private void OnSettingsSaved(Domain.Config.AppSettings settings) => _ = ApplySafeAsync(settings.Hotkeys);

	private async Task ApplySafeAsync(Dictionary<string, string> hotkeys)
	{
		try
		{
			await ApplyAsync(hotkeys);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Hotkeys not registered: {ex}");
		}
	}

	/// <summary>Registers <paramref name="hotkeys"/> (action name → gesture) in place of the current ones.</summary>
	internal async Task ApplyAsync(IReadOnlyDictionary<string, string>? hotkeys)
	{
		var wanted = HotkeyGesture.Actions
			.Select(a => (Action: a, Text: hotkeys?.GetValueOrDefault(a.ToString())))
			.Select(x => (x.Action, x.Text, Gesture: HotkeyGesture.Parse(x.Text)))
			.ToArray();

		await _gate.WaitAsync();
		try
		{
			// The same hotkeys saved again: nothing to do
			var key = string.Join("|", wanted.Select(w => w.Gesture?.ToString()));
			if (key == _applied)
				return;
			_applied = key;

			if (_hotkeys is null && wanted.All(w => w.Gesture is null))
			{
				_statuses = [.. wanted.Select(w => new HotkeyStatus(w.Action, null, false, Invalid(w.Text)))];
				Changed?.Invoke(this, EventArgs.Empty);
				return;
			}

			if (_hotkeys is null)
			{
				_hotkeys = _create();
				_hotkeys.Pressed += OnPressed;
			}

			await _hotkeys.UnregisterAllAsync();

			var statuses = new List<HotkeyStatus>(wanted.Length);
			var used = new Dictionary<string, HotkeyAction>();
			foreach (var (action, text, gesture) in wanted)
			{
				if (gesture is null)
				{
					statuses.Add(new HotkeyStatus(action, null, false, Invalid(text)));
					continue;
				}

				if (used.TryGetValue(gesture.ToString(), out var other))
				{
					statuses.Add(new HotkeyStatus(action, gesture, false, $"Also set for \"{HotkeyGesture.Title(other)}\"."));
					continue;
				}

				used[gesture.ToString()] = action;
				var registered = await _hotkeys.RegisterAsync((int)action, gesture);
				statuses.Add(new HotkeyStatus(action, gesture, registered, registered ? null
					: _hotkeys.Limitation is { } limitation && _hotkeys is UnsupportedGlobalHotkeys
						? limitation
						: $"{gesture} is taken by another app or the system."));
			}

			_statuses = statuses;
		}
		finally
		{
			_gate.Release();
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private static string? Invalid(string? text) =>
		string.IsNullOrWhiteSpace(text) ? null : $"\"{text}\" isn't a hotkey: use Ctrl, Alt or Meta with a letter or digit, or F1–F12.";

	private void OnPressed(int id)
	{
		if (!Enum.IsDefined(typeof(HotkeyAction), id))
			return;
		try
		{
			_actions.Run((HotkeyAction)id);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Hotkey action failed: {ex}");
		}
	}
}
