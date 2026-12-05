using System.Diagnostics;
using Avalonia.Threading;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.History;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Session;
using ED.Assistant.Presentation.Helpers.History;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.History;

/// <summary>
/// The Sessions page: every recorded game session with what it earned by activity and per hour,
/// the session being played first. Data gathered and not sold yet (bodies scanned and mapped,
/// organic samples) counts for the session that gathered it as soon as it's in the journal. Rebuilt
/// when a session ends, when the current one or the carried data changes, and once a minute for
/// its time played (only while the page is on screen).
/// </summary>
public partial class SessionsViewModel : LoadableViewModel
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly ISessionHistory _history;
	private readonly IUnsoldDataService? _unsold;
	private readonly ThreadingTimer _clock;

	// The page only changes with the history, the current session, the carried data or the minute
	private volatile IReadOnlyList<SessionStats>? _lastHistory;
	private volatile SessionStats? _lastSession;
	private volatile ExplorationLedger? _lastCarried;
	private long _lastMinute = -1;
	// Raised when the carried samples changed: the next update rebuilds even if nothing else did
	private volatile bool _samplesChanged;
	private int _unsoldRequested;

	[ObservableProperty]
	public partial SessionHistoryDisplay Display { get; private set; } = SessionHistoryDisplay.Empty;

	public SessionsViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, ISessionHistory history, IUnsoldDataService? unsold = null)
		: base(journalLoader, stateStore, memoryCache)
	{
		_history = history;
		_unsold = unsold;
		_history.Changed += OnHistoryChanged;
		if (_unsold is not null)
			_unsold.Changed += OnSamplesChanged;
		// Invalidate only refreshes the page on screen; otherwise it just marks it stale
		_clock = new ThreadingTimer(_ => Invalidate(), null, ClockRefresh, ClockRefresh);
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		// The carried samples are read once (the dashboard may have done it already); their own
		// changes come through Changed after that
		if (_unsold is { UnsoldOrganicValue: null } unsold && Interlocked.Exchange(ref _unsoldRequested, 1) == 0)
			_ = RefreshUnsoldAsync(unsold);

		var history = _history.Sessions;
		var session = state.Session;
		var carried = state.Exploration;
		var now = DateTime.UtcNow;
		var minute = now.Ticks / TimeSpan.TicksPerMinute;
		if (ReferenceEquals(history, _lastHistory) && ReferenceEquals(session, _lastSession) &&
		    ReferenceEquals(carried, _lastCarried) && !_samplesChanged && minute == Interlocked.Read(ref _lastMinute))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		_samplesChanged = false;
		var display = Build(history, session, carried, now);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(history, session, carried, display, now));
	}

	/// <summary>Shows <paramref name="history"/> and <paramref name="current"/>. Tests call it directly.</summary>
	internal void Apply(IReadOnlyList<SessionStats> history, SessionStats? current, DateTime utcNow,
		ExplorationLedger? carried = null) =>
		Apply(history, current, carried, Build(history, current, carried, utcNow), utcNow);

	private SessionHistoryDisplay Build(IReadOnlyList<SessionStats> history, SessionStats? current,
		ExplorationLedger? carried, DateTime utcNow) =>
		SessionHistoryDisplay.From(history, current, utcNow, carried,
			_unsold is { } unsold ? new Func<DateTime, decimal>(unsold.CollectedSince) : null);

	private void Apply(IReadOnlyList<SessionStats> history, SessionStats? current, ExplorationLedger? carried,
		SessionHistoryDisplay display, DateTime utcNow)
	{
		Display = display;
		_lastHistory = history;
		_lastSession = current;
		_lastCarried = carried;
		Interlocked.Exchange(ref _lastMinute, utcNow.Ticks / TimeSpan.TicksPerMinute);
	}

	private void OnHistoryChanged(object? sender, EventArgs e) => Invalidate();

	private static async Task RefreshUnsoldAsync(IUnsoldDataService unsold)
	{
		try
		{
			await unsold.RefreshAsync().ConfigureAwait(false);
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Sessions: unsold samples read failed: {ex}");
		}
	}

	private void OnSamplesChanged(object? sender, EventArgs e)
	{
		_samplesChanged = true;
		Invalidate();
	}

	protected override void OnDispose()
	{
		_history.Changed -= OnHistoryChanged;
		if (_unsold is not null)
			_unsold.Changed -= OnSamplesChanged;
		_clock.Dispose();
		base.OnDispose();
	}
}
