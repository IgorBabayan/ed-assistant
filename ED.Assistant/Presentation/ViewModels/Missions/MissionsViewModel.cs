using System.Globalization;
using Avalonia.Threading;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Presentation.Helpers.Missions;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.Missions;

/// <summary>
/// The Missions page: active missions, soonest expiry first, with their destination, reward and
/// time left. Rebuilt when the missions change, and once a minute for the times left (only while the
/// page is on screen: a hidden page just remembers it is stale).
/// </summary>
public partial class MissionsViewModel : LoadableViewModel
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly ThreadingTimer _clock;

	// The rows only change with the log or with the minute
	private volatile MissionLog? _lastLog;
	private long _lastMinute = -1;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoMissions))]
	public partial IReadOnlyList<MissionRow> Missions { get; private set; } = [];

	/// <summary>"3 / 20": the game allows 20 active missions.</summary>
	[ObservableProperty]
	public partial string ActiveText { get; private set; } = "0";

	[ObservableProperty]
	public partial string RewardText { get; private set; } = "—";

	/// <summary>Time left of the mission that expires next.</summary>
	[ObservableProperty]
	public partial string NextExpiryText { get; private set; } = "—";

	[ObservableProperty]
	public partial bool IsNextExpiryUrgent { get; private set; }

	/// <summary>"3 · 4.1 M": handed in this session.</summary>
	[ObservableProperty]
	public partial string CompletedText { get; private set; } = "0";

	public bool HasNoMissions => Missions.Count == 0;

	/// <summary>The game's limit of active missions.</summary>
	internal const int MissionLimit = 20;

	public MissionsViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
		// Invalidate only refreshes the page on screen; otherwise it just marks it stale
		_clock = new ThreadingTimer(_ => Invalidate(), null, ClockRefresh, ClockRefresh);
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var log = state.Missions;
		var now = DateTime.UtcNow;
		var minute = now.Ticks / TimeSpan.TicksPerMinute;
		if (ReferenceEquals(log, _lastLog) && minute == Interlocked.Read(ref _lastMinute))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var rows = MissionDisplay.Rows(log, now);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(log, rows, now));
	}

	/// <summary>Shows <paramref name="log"/> as of <paramref name="utcNow"/>. Tests call it directly.</summary>
	internal void Apply(MissionLog log, DateTime utcNow) => Apply(log, MissionDisplay.Rows(log, utcNow), utcNow);

	private void Apply(MissionLog log, IReadOnlyList<MissionRow> rows, DateTime utcNow)
	{
		Missions = rows;
		ActiveText = $"{log.Count.ToString(CultureInfo.InvariantCulture)} / {MissionLimit.ToString(CultureInfo.InvariantCulture)}";
		RewardText = MissionDisplay.Credits(log.TotalReward);

		var next = log.NextToExpire(utcNow);
		var left = next?.TimeLeft(utcNow);
		NextExpiryText = left is null ? "—" : MissionDisplay.TimeLeft(left);
		IsNextExpiryUrgent = MissionDisplay.UrgencyOf(left) is MissionUrgency.Urgent;

		CompletedText = log.Earnings > 0
			? $"{log.Completed.ToString(CultureInfo.InvariantCulture)} · {MissionDisplay.Credits(log.Earnings)}"
			: log.Completed.ToString(CultureInfo.InvariantCulture);

		_lastLog = log;
		Interlocked.Exchange(ref _lastMinute, utcNow.Ticks / TimeSpan.TicksPerMinute);
	}

	protected override void OnDispose()
	{
		_clock.Dispose();
		base.OnDispose();
	}
}
