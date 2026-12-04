using Avalonia.Threading;
using ED.Assistant.Application.History;
using ED.Assistant.Domain.Session;
using ED.Assistant.Presentation.Helpers.History;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.History;

/// <summary>
/// The Sessions page: every recorded game session with what it earned by activity and per hour,
/// the session being played first. Rebuilt when a session ends, when the current one changes, and
/// once a minute for its time played (only while the page is on screen).
/// </summary>
public partial class SessionsViewModel : LoadableViewModel
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly ISessionHistory _history;
	private readonly ThreadingTimer _clock;

	// The page only changes with the history, the current session or the minute
	private volatile IReadOnlyList<SessionStats>? _lastHistory;
	private volatile SessionStats? _lastSession;
	private long _lastMinute = -1;

	[ObservableProperty]
	public partial SessionHistoryDisplay Display { get; private set; } = SessionHistoryDisplay.Empty;

	public SessionsViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, ISessionHistory history) : base(journalLoader, stateStore, memoryCache)
	{
		_history = history;
		_history.Changed += OnHistoryChanged;
		// Invalidate only refreshes the page on screen; otherwise it just marks it stale
		_clock = new ThreadingTimer(_ => Invalidate(), null, ClockRefresh, ClockRefresh);
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var history = _history.Sessions;
		var session = state.Session;
		var now = DateTime.UtcNow;
		var minute = now.Ticks / TimeSpan.TicksPerMinute;
		if (ReferenceEquals(history, _lastHistory) && ReferenceEquals(session, _lastSession) &&
		    minute == Interlocked.Read(ref _lastMinute))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = SessionHistoryDisplay.From(history, session, now);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(history, session, display, now));
	}

	/// <summary>Shows <paramref name="history"/> and <paramref name="current"/>. Tests call it directly.</summary>
	internal void Apply(IReadOnlyList<SessionStats> history, SessionStats? current, DateTime utcNow) =>
		Apply(history, current, SessionHistoryDisplay.From(history, current, utcNow), utcNow);

	private void Apply(IReadOnlyList<SessionStats> history, SessionStats? current, SessionHistoryDisplay display, DateTime utcNow)
	{
		Display = display;
		_lastHistory = history;
		_lastSession = current;
		Interlocked.Exchange(ref _lastMinute, utcNow.Ticks / TimeSpan.TicksPerMinute);
	}

	private void OnHistoryChanged(object? sender, EventArgs e) => Invalidate();

	protected override void OnDispose()
	{
		_history.Changed -= OnHistoryChanged;
		_clock.Dispose();
		base.OnDispose();
	}
}
