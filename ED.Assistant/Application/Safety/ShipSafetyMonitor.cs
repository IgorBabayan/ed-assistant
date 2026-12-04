using System.Diagnostics;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Safety;

/// <summary>A danger the ship's status shows, said as soon as it starts.</summary>
public enum SafetyWarning
{
	/// <summary>Heat above 100%: modules are taking damage.</summary>
	Overheating,

	/// <summary>Another ship is pulling the commander out of supercruise.</summary>
	Interdiction,

	/// <summary>Main tank below 25% with no route plotted (the route tracker warns on a route).</summary>
	LowFuel
}

/// <summary>
/// Watches the live Status.json flags for overheating, interdiction and low fuel. Status.json changes
/// several times a second, so the handler only compares two integers unless a watched flag turns on.
/// A warning is said when its flag turns on (not while it stays on), at most once a minute (a fuel
/// scoop or a heat sink can flip the heat flag on and off), and only while flying the ship. The first
/// status read is only remembered: a flag already on when the app starts is not news.
/// </summary>
public sealed class ShipSafetyMonitor : IDisposable
{
	/// <summary>The same warning is not said again within this time.</summary>
	public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);

	private const uint Watched = GameStatus.OverheatingFlag | GameStatus.BeingInterdictedFlag | GameStatus.LowFuelFlag;

	private readonly IStatusWatchService _status;
	private readonly Action<SafetyWarning> _warn;
	private readonly Func<bool> _hasRoute;
	private readonly Lock _lock = new();
	private readonly DateTimeOffset[] _lastSaid = new DateTimeOffset[Enum.GetValues<SafetyWarning>().Length];
	private uint? _previous;

	/// <param name="warn">Called on the status watcher's thread for each warning due.</param>
	/// <param name="hasRoute">True while a route is plotted: low fuel is then the route tracker's to say.</param>
	public ShipSafetyMonitor(IStatusWatchService status, Action<SafetyWarning> warn, Func<bool>? hasRoute = null)
	{
		_status = status;
		_warn = warn;
		_hasRoute = hasRoute ?? (() => false);
		_previous = status.Current?.Flags;
		_status.StatusChanged += OnStatusChanged;
	}

	public void Dispose() => _status.StatusChanged -= OnStatusChanged;

	private void OnStatusChanged(object? sender, GameStatus status) => OnStatus(status);

	/// <summary>One status read. Internal for the tests.</summary>
	internal void OnStatus(GameStatus status)
	{
		Span<SafetyWarning> due = stackalloc SafetyWarning[3];
		var count = 0;

		lock (_lock)
		{
			var previous = _previous;
			_previous = status.Flags;

			// The first reading is the baseline; then only watched flags that just turned on matter
			if (previous is not { } before)
				return;
			var started = status.Flags & ~before & Watched;
			if (started == 0 || !status.IsInMainShip)
				return;

			var now = status.Timestamp == default ? DateTimeOffset.UtcNow : status.Timestamp;
			if ((started & GameStatus.OverheatingFlag) != 0 && Due(SafetyWarning.Overheating, now))
				due[count++] = SafetyWarning.Overheating;
			if ((started & GameStatus.BeingInterdictedFlag) != 0 && Due(SafetyWarning.Interdiction, now))
				due[count++] = SafetyWarning.Interdiction;
			if ((started & GameStatus.LowFuelFlag) != 0 && !_hasRoute() && Due(SafetyWarning.LowFuel, now))
				due[count++] = SafetyWarning.LowFuel;
		}

		// Outside the lock: the voice may take its time
		for (var i = 0; i < count; i++)
		{
			try
			{
				_warn(due[i]);
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Safety warning {due[i]} failed: {ex}");
			}
		}
	}

	/// <summary>Not said within the cooldown; marks it said. Inside the lock.</summary>
	private bool Due(SafetyWarning warning, DateTimeOffset now)
	{
		var last = _lastSaid[(int)warning];
		if (last != default && now - last < Cooldown)
			return false;
		_lastSaid[(int)warning] = now;
		return true;
	}
}
