using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.Helpers.Overlay;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.Overlay;

/// <summary>
/// The compact always-on-top window: the current system with its planets and their biology (and their mapping
/// while the Explorer plugin runs), the next jump and fuel, the sample distance, the blocks plugins add, and the
/// session's earnings and unsold data. It listens only while shown (<see cref="Activate"/> / <see cref="Deactivate"/>),
/// and the same display records as the dashboard are built once per change; an unchanged one isn't posted to the
/// UI thread. Status.json (rewritten several times a second) only rebuilds the body list when the body the
/// commander is at or the surface scanner changes.
/// </summary>
public sealed partial class OverlayViewModel : ObservableObject, IDisposable
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	/// <summary>The Explorer plugin: while it runs the body list shows the mapping and every planet.</summary>
	internal const string ExplorerPluginKey = "ED.Assistant.Plugins.Explorer";

	/// <summary>Window widths: the mapping column needs the wider one.</summary>
	internal const double CompactWidth = 400;
	internal const double ExplorerWidth = 520;

	private readonly IJournalStateStore _stateStore;
	private readonly IOverlayStateStore _overlayState;
	private readonly IRouteTracker? _routeTracker;
	private readonly ISampleDistanceTracker? _sampleTracker;
	private readonly IUnsoldDataService? _unsold;
	private readonly IPluginOverlaySection[] _hostSections;
	private readonly IPluginRuntime? _runtime;
	private readonly IStatusWatchService? _status;
	// Guards the body list's inputs: built from the journal thread, the status thread and the UI thread
	private readonly Lock _explorationLock = new();
	private OverlayFocus _focus;
	private bool _explorerActive;
	private OverlayExplorationDisplay _builtExploration = OverlayExplorationDisplay.Empty;
	// The app's own blocks, then the running plugins' (replaced when a plugin is loaded or unloaded)
	private IPluginOverlaySection[] _pluginSections;
	private ThreadingTimer? _clock;
	private bool _isActive;

	[ObservableProperty]
	public partial OverlaySystemDisplay CurrentSystem { get; private set; } = OverlaySystemDisplay.Waiting;

	/// <summary>The current system's planets: biology, and mapping while the Explorer plugin runs.</summary>
	[ObservableProperty]
	public partial OverlayExplorationDisplay Exploration { get; private set; } = OverlayExplorationDisplay.Empty;

	/// <summary>The Explorer plugin runs: the planet count and the mapping column show.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(WindowWidth))]
	public partial bool IsExplorerActive { get; private set; }

	public double WindowWidth => IsExplorerActive ? ExplorerWidth : CompactWidth;

	/// <summary>Kept above the game's window; the pin button toggles it.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PinText))]
	public partial bool IsPinned { get; private set; } = true;

	/// <summary>The pin button's tooltip.</summary>
	public string PinText => IsPinned ? "Unpin: let other windows cover it" : "Pin: keep it above other windows";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NextJump))]
	public partial RouteDisplay Route { get; private set; } = RouteDisplay.Hidden;

	[ObservableProperty]
	public partial SampleDistanceDisplay Sample { get; private set; } = SampleDistanceDisplay.Hidden;

	[ObservableProperty]
	public partial SessionDisplay Session { get; private set; } = SessionDisplay.Hidden;

	/// <summary>The plugins' blocks that have something to show, in plugin load order.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasPluginSections))]
	public partial IReadOnlyList<PluginOverlayContent> PluginSections { get; private set; } = [];

	public bool HasPluginSections => PluginSections.Count > 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(OpacityText))]
	public partial double Opacity { get; private set; } = OverlayState.DefaultOpacity;

	/// <summary>"Next: Sirius (A · Scoop)".</summary>
	public string NextJump => Route.Upcoming.Count > 0
		? $"Next: {Route.Upcoming[0].Name} ({Route.Upcoming[0].Label})"
		: string.Empty;

	/// <summary>"90%": the opacity button's tooltip.</summary>
	public string OpacityText => $"Opacity {(Opacity * 100).ToString("0", CultureInfo.InvariantCulture)}%";

	public OverlayViewModel(IJournalStateStore stateStore, IOverlayStateStore overlayState,
		IRouteTracker? routeTracker = null, ISampleDistanceTracker? sampleTracker = null, IUnsoldDataService? unsold = null,
		IEnumerable<IPluginOverlaySection>? pluginSections = null, IPluginRuntime? runtime = null,
		IStatusWatchService? status = null)
	{
		_stateStore = stateStore;
		_overlayState = overlayState;
		_routeTracker = routeTracker;
		_sampleTracker = sampleTracker;
		_unsold = unsold;
		_hostSections = pluginSections?.ToArray() ?? [];
		_runtime = runtime;
		_status = status;
		_pluginSections = CollectSections();
		_explorerActive = IsExplorerActive = runtime?.IsActive(ExplorerPluginKey) == true;
		var saved = overlayState.Load();
		Opacity = saved.Opacity;
		IsPinned = saved.IsPinned;
		if (_runtime is not null)
			_runtime.Changed += OnPluginsChanged;
	}

	/// <summary>Starts following the game: called when the window opens.</summary>
	public void Activate()
	{
		if (_isActive)
			return;
		_isActive = true;

		_stateStore.StateChanged += OnStateChanged;
		if (_routeTracker is not null)
			_routeTracker.ProgressChanged += OnRouteChanged;
		if (_sampleTracker is not null)
			_sampleTracker.ProgressChanged += OnSampleChanged;
		if (_unsold is not null)
			_unsold.Changed += OnUnsoldChanged;
		foreach (var section in _pluginSections)
			section.Changed += OnPluginSectionChanged;
		if (_status is not null)
		{
			_status.StatusChanged += OnStatusChanged;
			lock (_explorationLock)
				_focus = Focus(_status.Current);
		}

		Route = RouteDisplay.From(_routeTracker?.Current);
		Sample = SampleDistanceDisplay.From(_sampleTracker?.Current);
		PluginSections = ReadPluginSections();
		Apply(_stateStore.CurrentState);
		UpdateExploration(_stateStore.CurrentState);
		_clock = new ThreadingTimer(_ => Apply(_stateStore.CurrentState), null, ClockRefresh, ClockRefresh);
	}

	/// <summary>Stops listening: called when the window closes, so a closed overlay costs nothing.</summary>
	public void Deactivate()
	{
		if (!_isActive)
			return;
		_isActive = false;

		_stateStore.StateChanged -= OnStateChanged;
		if (_routeTracker is not null)
			_routeTracker.ProgressChanged -= OnRouteChanged;
		if (_sampleTracker is not null)
			_sampleTracker.ProgressChanged -= OnSampleChanged;
		if (_unsold is not null)
			_unsold.Changed -= OnUnsoldChanged;
		foreach (var section in _pluginSections)
			section.Changed -= OnPluginSectionChanged;
		if (_status is not null)
			_status.StatusChanged -= OnStatusChanged;
		_clock?.Dispose();
		_clock = null;
	}

	public void Dispose()
	{
		if (_runtime is not null)
			_runtime.Changed -= OnPluginsChanged;
		Deactivate();
	}

	/// <summary>
	/// A plugin was loaded or unloaded: its blocks come or go. Raised before an unloaded plugin is disposed, so its
	/// blocks are let go of first.
	/// </summary>
	private void OnPluginsChanged(object? sender, EventArgs e)
	{
		var sections = CollectSections();
		var old = Interlocked.Exchange(ref _pluginSections, sections);

		var explorer = _runtime?.IsActive(ExplorerPluginKey) == true;
		bool explorerChanged;
		lock (_explorationLock)
		{
			explorerChanged = explorer != _explorerActive;
			_explorerActive = explorer;
		}
		if (explorerChanged)
			OnUIThread(() => IsExplorerActive = explorer);

		if (!_isActive)
			return;

		if (explorerChanged)
			UpdateExploration(_stateStore.CurrentState);

		foreach (var section in old.Except(sections))
			section.Changed -= OnPluginSectionChanged;
		foreach (var section in sections.Except(old))
			section.Changed += OnPluginSectionChanged;

		var content = ReadPluginSections();
		OnUIThread(() => PluginSections = content);
	}

	private IPluginOverlaySection[] CollectSections() => _runtime is null
		? _hostSections
		: [.. _hostSections, .. _runtime.GetServices<IPluginOverlaySection>()];

	[RelayCommand]
	private void TogglePin()
	{
		var next = !IsPinned;
		_overlayState.Save(_overlayState.Load() with { IsPinned = next });
		IsPinned = next;
	}

	[RelayCommand]
	private void CycleOpacity()
	{
		var state = _overlayState.Load();
		var next = state.NextOpacity();
		_overlayState.Save(state with { Opacity = next });
		Opacity = next;
	}

	/// <summary>Builds the system and session lines; posts them only when they changed.</summary>
	internal void Apply(JournalState state)
	{
		var system = OverlaySystemDisplay.From(state);
		var session = SessionDisplay.From(state.Session, DateTime.UtcNow, _unsold);
		if (system == CurrentSystem && session == Session)
			return;

		OnUIThread(() =>
		{
			CurrentSystem = system;
			Session = session;
		});
	}

	private void OnStateChanged(object? sender, JournalState state)
	{
		Apply(state);
		UpdateExploration(state);
	}

	/// <summary>
	/// Rebuilds the body list; posts it only when it changed. Built and posted inside the lock, so a newer list
	/// is never overtaken by an older one.
	/// </summary>
	internal void UpdateExploration(JournalState state)
	{
		lock (_explorationLock)
		{
			var display = OverlayExplorationDisplay.From(state, _explorerActive, _focus);
			if (display.Equals(_builtExploration))
				return;

			_builtExploration = display;
			OnUIThread(() => Exploration = display);
		}
	}

	/// <summary>
	/// Status.json changes several times a second while flying: only a new nearby body or the surface scanner
	/// opening or closing rebuilds the list.
	/// </summary>
	private void OnStatusChanged(object? sender, GameStatus status)
	{
		var focus = Focus(status);
		lock (_explorationLock)
		{
			if (focus == _focus)
				return;
			_focus = focus;
		}

		UpdateExploration(_stateStore.CurrentState);
	}

	private static OverlayFocus Focus(GameStatus? status) => status is { } current
		? new OverlayFocus(current.BodyName, current.MappingBody)
		: OverlayFocus.None;

	private void OnUnsoldChanged(object? sender, EventArgs e) => Apply(_stateStore.CurrentState);

	private void OnRouteChanged(object? sender, RouteProgress? progress)
	{
		var display = RouteDisplay.From(progress);
		OnUIThread(() => Route = display);
	}

	private void OnSampleChanged(object? sender, SampleProgress? progress)
	{
		var display = SampleDistanceDisplay.From(progress);
		OnUIThread(() => Sample = display);
	}

	private void OnPluginSectionChanged(object? sender, EventArgs e)
	{
		var sections = ReadPluginSections();
		OnUIThread(() => PluginSections = sections);
	}

	/// <summary>A handful of blocks: read whole on every change. A throwing plugin only loses its own block.</summary>
	private IReadOnlyList<PluginOverlayContent> ReadPluginSections()
	{
		var all = Volatile.Read(ref _pluginSections);
		if (all.Length == 0)
			return [];

		var sections = new List<PluginOverlayContent>(all.Length);
		foreach (var section in all)
		{
			try
			{
				if (section.Current is { } content)
					sections.Add(content);
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Overlay section {section.GetType().FullName} failed: {ex.Message}");
			}
		}
		return sections;
	}

	/// <summary>Runs a change of bound properties on the UI thread; tests run it inline.</summary>
	internal Action<Action> OnUIThread { get; set; } = Post;

	private static void Post(Action action)
	{
		if (Dispatcher.UIThread.CheckAccess())
			action();
		else
			Dispatcher.UIThread.Post(action);
	}
}
