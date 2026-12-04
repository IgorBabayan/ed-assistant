using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>The operating system's global hotkeys: keys that reach the app while the game has focus.</summary>
public interface IGlobalHotkeys : IDisposable
{
	/// <summary>Null when global hotkeys work here; otherwise why not (shown in Settings).</summary>
	string? Limitation { get; }

	/// <summary>Raised on a background (or the UI) thread with the id of the hotkey pressed.</summary>
	event Action<int>? Pressed;

	/// <summary>False when the combination can't be had (another app holds it).</summary>
	Task<bool> RegisterAsync(int id, HotkeyGesture gesture);

	Task UnregisterAllAsync();
}

/// <summary>Where nothing global can be registered: says why.</summary>
internal sealed class UnsupportedGlobalHotkeys(string limitation) : IGlobalHotkeys
{
	public string? Limitation { get; } = limitation;

	public event Action<int>? Pressed { add { } remove { } }

	public Task<bool> RegisterAsync(int id, HotkeyGesture gesture) => Task.FromResult(false);

	public Task UnregisterAllAsync() => Task.CompletedTask;

	public void Dispose() { }
}
