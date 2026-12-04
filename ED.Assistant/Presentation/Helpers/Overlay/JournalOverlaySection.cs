using ED.Assistant.Plugins;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// An overlay block of the app itself, built from the journal state. It listens to the state only
/// while the overlay listens to it (the overlay unsubscribes when it closes), rebuilds its content
/// only when its part of the state changed, and raises <see cref="Changed"/> only when the text did.
/// A block that shows times left also refreshes once a minute while listened to.
/// </summary>
public abstract class JournalOverlaySection : IPluginOverlaySection, IDisposable
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly IJournalStateStore _stateStore;
	private readonly Lock _lock = new();
	private EventHandler? _changed;
	private ThreadingTimer? _clock;
	private object? _source;
	private PluginOverlayContent? _content;
	private bool _isBuilt;

	protected JournalOverlaySection(IJournalStateStore stateStore) => _stateStore = stateStore;

	/// <summary>True when the text depends on the time (times left): refreshed every minute while shown.</summary>
	protected virtual bool ShowsTime => false;

	/// <summary>The part of the state the block shows; the block is rebuilt only when it changes (by reference).</summary>
	protected abstract object? SourceOf(JournalState state);

	/// <summary>Whether two sources are the same state: by reference, unless the block shows several parts.</summary>
	protected virtual bool SameSource(object? previous, object? current) => ReferenceEquals(previous, current);

	/// <summary>The block for <paramref name="state"/>; null hides it.</summary>
	protected abstract PluginOverlayContent? Build(JournalState state, DateTime utcNow);

	public PluginOverlayContent? Current
	{
		get
		{
			lock (_lock)
			{
				// Nobody listening: nothing kept it current, so check the state (cheap when it's the same)
				if (!_isBuilt || _changed is null)
					Refresh(_stateStore.CurrentState, force: false);
				return _content;
			}
		}
	}

	public event EventHandler? Changed
	{
		add
		{
			lock (_lock)
			{
				var first = _changed is null;
				_changed += value;
				if (!first)
					return;

				_stateStore.StateChanged += OnStateChanged;
				if (ShowsTime)
					_clock = new ThreadingTimer(_ => OnClock(), null, ClockRefresh, ClockRefresh);
			}
		}
		remove
		{
			lock (_lock)
			{
				_changed -= value;
				if (_changed is not null)
					return;

				_stateStore.StateChanged -= OnStateChanged;
				_clock?.Dispose();
				_clock = null;
				// Not listened to: the next reader builds it again from the current state
				_isBuilt = false;
			}
		}
	}

	public void Dispose()
	{
		lock (_lock)
		{
			_stateStore.StateChanged -= OnStateChanged;
			_clock?.Dispose();
			_clock = null;
			_changed = null;
		}
		GC.SuppressFinalize(this);
	}

	/// <summary>The clock: rebuilds the times left. Internal for the tests.</summary>
	internal void OnClock() => Update(_stateStore.CurrentState, force: true);

	private void OnStateChanged(object? sender, JournalState state) => Update(state, force: false);

	private void Update(JournalState state, bool force)
	{
		EventHandler? changed;
		lock (_lock)
		{
			if (!Refresh(state, force))
				return;
			changed = _changed;
		}

		changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Rebuilds the content; true when it changed. Inside the lock.</summary>
	private bool Refresh(JournalState state, bool force)
	{
		var source = SourceOf(state);
		if (_isBuilt && !force && SameSource(_source, source))
			return false;

		var content = Build(state, DateTime.UtcNow);
		var changed = !_isBuilt || !SameContent(content, _content);
		_source = source;
		_content = content;
		_isBuilt = true;
		return changed;
	}

	private static bool SameContent(PluginOverlayContent? a, PluginOverlayContent? b) =>
		a is null || b is null
			? a is null && b is null
			: a.Title == b.Title && a.Headline == b.Headline && a.CopyHeadline == b.CopyHeadline &&
			  a.Lines.SequenceEqual(b.Lines);
}
