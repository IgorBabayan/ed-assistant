using System.Diagnostics;
using ED.Assistant.Domain.Missions;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Application.Missions;

public interface IMissionExpiryWatcher
{
	/// <summary>The missions changed (or the game started / stopped): re-arms the warning timer.</summary>
	/// <param name="isPlaying">False once the game is closed: nothing is said until it runs again.</param>
	void OnMissions(MissionLog missions, bool isPlaying);

	/// <summary>Stops warning: the journal watcher stopped.</summary>
	void Stop();
}

/// <summary>
/// Warns once per mission when it has <see cref="WarningBefore"/> or less left. No polling: one
/// timer is armed for the next mission due a warning and re-armed whenever the missions change, so
/// it costs nothing between warnings. Only live (started by the journal watcher, while the game runs).
/// </summary>
public sealed class MissionExpiryWatcher : IMissionExpiryWatcher, IDisposable
{
	public static readonly TimeSpan WarningBefore = TimeSpan.FromHours(1);

	// Timers can't wait longer than ~49 days; a day is plenty, the next change re-arms it anyway
	private static readonly TimeSpan LongestWait = TimeSpan.FromDays(1);

	private readonly Action<Mission, TimeSpan> _warn;
	private readonly Func<DateTime> _utcNow;
	private readonly HashSet<long> _warned = [];
	private readonly Lock _lock = new();
	private readonly ThreadingTimer _timer;
	private MissionLog _missions = MissionLog.Empty;
	private bool _isPlaying;

	/// <param name="warn">Said for each mission due a warning, with its time left; called on a timer thread.</param>
	/// <param name="utcNow">The clock; tests set it.</param>
	public MissionExpiryWatcher(Action<Mission, TimeSpan> warn, Func<DateTime>? utcNow = null)
	{
		_warn = warn;
		_utcNow = utcNow ?? (() => DateTime.UtcNow);
		_timer = new ThreadingTimer(_ => Check(), null, Timeout.Infinite, Timeout.Infinite);
	}

	/// <summary>When the timer is set to fire next (UTC); null when nothing is due. For the tests.</summary>
	internal DateTime? NextCheck { get; private set; }

	public void OnMissions(MissionLog missions, bool isPlaying)
	{
		ArgumentNullException.ThrowIfNull(missions);

		lock (_lock)
		{
			// Every journal batch calls this: nothing to do when neither changed
			if (ReferenceEquals(missions, _missions) && isPlaying == _isPlaying)
				return;

			_missions = missions;
			_isPlaying = isPlaying;
		}

		Check();
	}

	public void Stop()
	{
		lock (_lock)
		{
			_isPlaying = false;
			Arm(null);
		}
	}

	public void Dispose() => _timer.Dispose();

	/// <summary>The toast's text: "Deliver 12 units of Gold · 45 min left · Sol".</summary>
	public static string Describe(Mission mission, TimeSpan left)
	{
		var minutes = Math.Max(1, (int)Math.Round(left.TotalMinutes));
		var text = $"{mission.Name} · {minutes} min left";
		return string.IsNullOrWhiteSpace(mission.DestinationSystem) ? text : $"{text} · {mission.DestinationSystem}";
	}

	/// <summary>Warns for every mission now due, then arms the timer for the next one.</summary>
	internal void Check()
	{
		List<(Mission Mission, TimeSpan Left)> due = [];
		lock (_lock)
		{
			if (!_isPlaying)
			{
				Arm(null);
				return;
			}

			var now = _utcNow();
			DateTime? next = null;
			// Forget handed-in missions, so a log that doesn't name them doesn't grow the set forever
			_warned.IntersectWith(_missions.Missions.Select(m => m.Id));

			foreach (var mission in _missions.Missions)
			{
				if (mission.Expiry is not { } expiry || expiry <= now || _warned.Contains(mission.Id))
					continue;

				var warnAt = expiry - WarningBefore;
				if (warnAt <= now)
				{
					_warned.Add(mission.Id);
					due.Add((mission, expiry - now));
				}
				else if (next is null || warnAt < next)
				{
					next = warnAt;
				}
			}

			Arm(next is { } at ? at - now : null, next);
		}

		// Outside the lock: the voice may take its time
		foreach (var (mission, left) in due)
		{
			try
			{
				_warn(mission, left);
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Mission expiry warning failed: {ex}");
			}
		}
	}

	private void Arm(TimeSpan? wait, DateTime? at = null)
	{
		NextCheck = wait is null ? null : at;
		try
		{
			_timer.Change(wait is { } delay ? Clamp(delay) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		}
		catch (ObjectDisposedException)
		{
			// Disposed while the app closes
		}
	}

	private static TimeSpan Clamp(TimeSpan wait) =>
		wait < TimeSpan.Zero ? TimeSpan.Zero : wait > LongestWait ? LongestWait : wait;
}
