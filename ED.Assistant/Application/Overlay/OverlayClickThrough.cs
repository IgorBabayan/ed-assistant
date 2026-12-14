using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Overlay;

/// <summary>
/// Says when the overlay windows let the mouse through to the game: while the FSS or the surface scanner (DSS)
/// is open. Steering the FSS with the mouse often crosses an overlay, and a right click there (to focus a
/// signal, or to fire a probe) must reach the game, not the overlay. Outside those modes the overlays take the
/// mouse as usual (drag, buttons, copying the system name).
/// </summary>
public interface IOverlayClickThrough
{
	/// <summary>The mouse goes through the overlays now.</summary>
	bool IsActive { get; }

	/// <summary>
	/// <see cref="IsActive"/> changed; raised on the Status.json thread, only on a change. Status.json is
	/// followed only while something listens (an overlay is open).
	/// </summary>
	event EventHandler? Changed;
}

internal sealed class OverlayClickThrough : IOverlayClickThrough
{
	private readonly IStatusWatchService? _status;
	private readonly Lock _lock = new();
	private EventHandler? _changed;
	private bool _isActive;

	public OverlayClickThrough(IStatusWatchService? status = null) => _status = status;

	public bool IsActive => Volatile.Read(ref _isActive);

	public event EventHandler? Changed
	{
		add
		{
			lock (_lock)
			{
				var first = _changed is null;
				_changed += value;
				if (!first || _status is null)
					return;
				_status.StatusChanged += OnStatusChanged;
				Volatile.Write(ref _isActive, IsScanning(_status.Current));
			}
		}
		remove
		{
			lock (_lock)
			{
				_changed -= value;
				if (_changed is not null || _status is null)
					return;
				_status.StatusChanged -= OnStatusChanged;
				Volatile.Write(ref _isActive, false);
			}
		}
	}

	/// <summary>The FSS (GuiFocus 9) or the surface scanner (10) is on screen.</summary>
	internal static bool IsScanning(GameStatus? status) =>
		status is { GuiFocus: GameStatus.FssFocus or GameStatus.SurfaceScannerFocus };

	// Several times a second: a comparison, and the event only when the mode changes
	private void OnStatusChanged(object? sender, GameStatus status)
	{
		var scanning = IsScanning(status);
		EventHandler? changed;
		lock (_lock)
		{
			if (scanning == _isActive)
				return;
			Volatile.Write(ref _isActive, scanning);
			changed = _changed;
		}

		changed?.Invoke(this, EventArgs.Empty);
	}
}
