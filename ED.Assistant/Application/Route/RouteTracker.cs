using System.Diagnostics;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Route;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Route;

/// <summary>
/// Status.json changes several times a second and the fuel in it with every tonne burned, so the
/// status path does integer arithmetic only and rebuilds <see cref="RouteProgress"/> just when the
/// jumps the fuel lasts or the low-fuel state change. Fuel use per jump is the highest of the last
/// few jumps: a cautious estimate, the warning comes a little early rather than late.
/// Says "low fuel" once each time the fuel stops reaching the next scoopable star.
/// </summary>
public sealed class RouteTracker : IRouteTracker, IDisposable
{
	internal const int UpcomingCount = 3;
	internal const int FuelWindow = 5;

	private readonly INavRouteWatchService _routes;
	private readonly IStatusWatchService _status;
	private readonly VoiceAnnouncer? _voice;
	private readonly Lock _lock = new();

	private IReadOnlyList<NavRouteEntry> _route;
	private long? _system;
	private double? _fuel;

	// Fuel used by the last jumps (ring buffer); 0 = empty slot
	private readonly double[] _fuelUsed = new double[FuelWindow];
	private int _fuelUsedNext;
	private double _fuelPerJump;
	private DateTime _lastJump;

	// Position on the route, kept to search forward from it
	private int _index = -1;

	private RouteProgress? _current;
	private bool _lowAnnounced;

	public RouteTracker(INavRouteWatchService routes, IStatusWatchService status, VoiceAnnouncer? voice = null)
	{
		_routes = routes;
		_status = status;
		_voice = voice;
		_route = routes.Current;
		_fuel = status.Current?.FuelMain;

		_routes.RouteChanged += OnRouteChanged;
		_status.StatusChanged += OnStatusChanged;
		lock (_lock)
			Recompute();
	}

	public RouteProgress? Current
	{
		get
		{
			lock (_lock)
				return _current;
		}
	}

	public event EventHandler<RouteProgress?>? ProgressChanged;

	public void Dispose()
	{
		_routes.RouteChanged -= OnRouteChanged;
		_status.StatusChanged -= OnStatusChanged;
	}

	public void OnJournal(long? currentSystemAddress, FSDJumpEvent? lastJump)
	{
		RouteProgress? low;
		lock (_lock)
		{
			var learned = Learn(lastJump);
			if (currentSystemAddress == _system && !learned)
				return;

			_system = currentSystemAddress;
			low = Recompute();
		}
		Announce(low);
	}

	private void OnRouteChanged(object? sender, IReadOnlyList<NavRouteEntry> route)
	{
		RouteProgress? low;
		lock (_lock)
		{
			_route = route;
			_index = -1;
			low = Recompute();
		}
		Announce(low);
	}

	private void OnStatusChanged(object? sender, GameStatus status)
	{
		// On foot or in an SRV the status has no fuel: keep the ship's last reading
		if (status.FuelMain is not { } fuel)
			return;

		RouteProgress? low;
		lock (_lock)
		{
			_fuel = fuel;
			// Not on a route: only remember the fuel
			if (_current is null)
				return;

			var fuelJumps = FuelJumps();
			if (fuelJumps == _current.FuelJumps)
				return;

			low = Publish(_current with { FuelJumps = fuelJumps });
		}
		Announce(low);
	}

	/// <summary>A new jump's fuel use joins the window. True if the estimate changed.</summary>
	private bool Learn(FSDJumpEvent? jump)
	{
		// Same jump seen again (watcher restart, every journal batch), or a taxi or multicrew jump
		if (jump is null || jump.Timestamp <= _lastJump)
			return false;
		_lastJump = jump.Timestamp;
		if (jump.FuelUsed <= 0)
			return false;

		_fuelUsed[_fuelUsedNext] = jump.FuelUsed;
		_fuelUsedNext = (_fuelUsedNext + 1) % FuelWindow;

		var highest = 0d;
		foreach (var used in _fuelUsed)
			highest = Math.Max(highest, used);
		var changed = highest != _fuelPerJump;
		_fuelPerJump = highest;
		return changed;
	}

	private int? FuelJumps() =>
		_fuel is { } fuel && _fuelPerJump > 0 ? (int)Math.Floor(fuel / _fuelPerJump) : null;

	/// <summary>Rebuilds the progress from the route and the current system. Inside the lock.</summary>
	private RouteProgress? Recompute()
	{
		var index = FindIndex();
		// No route, or already at its destination
		if (_route.Count < 2 || index >= _route.Count - 1)
		{
			_index = -1;
			if (_current is null)
				return null;
			_current = null;
			_lowAnnounced = false;
			ProgressChanged?.Invoke(this, null);
			return null;
		}

		_index = index;
		var remaining = _route.Count - 1 - index;
		var distance = 0d;
		int? toScoopable = null;
		for (var i = index + 1; i < _route.Count; i++)
		{
			distance += _route[i - 1].DistanceTo(_route[i]);
			if (toScoopable is null && _route[i].IsScoopable)
				toScoopable = i - index;
		}

		var upcoming = new NavRouteEntry[Math.Min(UpcomingCount, remaining)];
		for (var i = 0; i < upcoming.Length; i++)
			upcoming[i] = _route[index + 1 + i];

		return Publish(new RouteProgress(_route[^1], remaining, distance, upcoming, toScoopable, FuelJumps()));
	}

	/// <summary>
	/// The current system's place on the route; the plotted-from system (0) when it isn't on it.
	/// Searches forward from the last place first: jumps follow the route.
	/// </summary>
	private int FindIndex()
	{
		if (_system is not { } system || _route.Count == 0)
			return 0;

		var start = Math.Max(_index, 0);
		for (var i = start; i < _route.Count; i++)
			if (_route[i].SystemAddress == system)
				return i;
		for (var i = 0; i < start; i++)
			if (_route[i].SystemAddress == system)
				return i;
		return 0;
	}

	/// <summary>Stores and raises the progress; returns it when "low fuel" should be said.</summary>
	private RouteProgress? Publish(RouteProgress progress)
	{
		var previous = _current;
		_current = progress;
		if (previous is not null && SameAsShown(previous, progress))
			return null;

		ProgressChanged?.Invoke(this, progress);

		if (!progress.IsFuelLow)
		{
			_lowAnnounced = false;
			return null;
		}
		if (_lowAnnounced)
			return null;
		_lowAnnounced = true;
		return progress;
	}

	private static bool SameAsShown(RouteProgress a, RouteProgress b) =>
		ReferenceEquals(a.Destination, b.Destination) &&
		a.JumpsLeft == b.JumpsLeft &&
		a.JumpsToScoopable == b.JumpsToScoopable &&
		a.FuelJumps == b.FuelJumps &&
		a.Upcoming.Count == b.Upcoming.Count &&
		(a.Upcoming.Count == 0 || ReferenceEquals(a.Upcoming[0], b.Upcoming[0]));

	// Outside the lock: the voice may look up templates and queue speech
	private void Announce(RouteProgress? progress)
	{
		if (progress is null || _voice is null)
			return;

		try
		{
			_voice.FuelLow(progress);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Low fuel announcement failed: {ex}");
		}
	}
}
