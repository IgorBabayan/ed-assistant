using System.Diagnostics;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Presentation.ViewModels.Overlay;

/// <summary>
/// The exobiology &amp; explorer popup: the current system's planets with their biology, and their mapping while
/// the Explorer plugin runs, and the species still to collect on each (the Exobiology page's builder and
/// predictions). It listens only while shown (<see cref="Activate"/> / <see cref="Deactivate"/>);
/// the list is built once per change and an unchanged one isn't posted to the UI thread. Status.json (rewritten
/// several times a second) only rebuilds it when the body the commander is at or the surface scanner changes.
/// </summary>
public sealed partial class ExplorationOverlayViewModel : OverlayWindowViewModel
{
	/// <summary>The Explorer plugin: while it runs the list shows the mapping and every planet.</summary>
	internal const string ExplorerPluginKey = "ED.Assistant.Plugins.Explorer";

	/// <summary>Window widths: the mapping column needs the wider one.</summary>
	internal const double CompactWidth = 400;
	internal const double ExplorerWidth = 520;

	private readonly IJournalStateStore _stateStore;
	private readonly IPluginRuntime? _runtime;
	private readonly IStatusWatchService? _status;
	private readonly IGenusCatalog? _genusCatalog;
	// Read once from the database, then kept: the species predictions need it
	private IReadOnlyList<Genus>? _catalog;
	// The species per body, rebuilt only when the biology in the journal changed (not for Status.json)
	private object? _speciesKey;
	private IReadOnlyDictionary<int, OverlaySpeciesList>? _species;
	// Guards the list's inputs: built from the journal thread, the status thread and the UI thread
	private readonly Lock _lock = new();
	private OverlayFocus _focus;
	private bool _explorerActive;
	private bool _isActive;
	private OverlayExplorationDisplay _built = OverlayExplorationDisplay.Empty;
	private OverlaySystemDisplay _builtSystem = OverlaySystemDisplay.Waiting;

	/// <summary>The current system's planets: biology, and mapping while the Explorer plugin runs.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(EmptyText))]
	public partial OverlayExplorationDisplay Exploration { get; private set; } = OverlayExplorationDisplay.Empty;

	/// <summary>The Explorer plugin runs: the planet count and the mapping column show.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(WindowWidth))]
	public partial bool IsExplorerActive { get; private set; }

	public double WindowWidth => IsExplorerActive ? ExplorerWidth : CompactWidth;

	/// <summary>Shown while the list is empty: nothing found yet, or (Explorer) everything mapped and collected.</summary>
	public string EmptyText => IsExplorerActive
		? Exploration.PlanetCount > 0 ? "Nothing left to map or collect in this system."
		: "No planets scanned in this system yet. Honk (FSS) to find them."
		: "No biological signals in this system yet. Install or enable the Explorer plugin to see every planet and its mapping.";

	public ExplorationOverlayViewModel(IJournalStateStore stateStore, IExplorationOverlayStateStore overlayState,
		IPluginRuntime? runtime = null, IStatusWatchService? status = null, IGenusCatalog? genusCatalog = null)
		: base(overlayState)
	{
		_stateStore = stateStore;
		_runtime = runtime;
		_status = status;
		_genusCatalog = genusCatalog;
		_explorerActive = IsExplorerActive = runtime?.IsActive(ExplorerPluginKey) == true;
		if (_runtime is not null)
			_runtime.Changed += OnPluginsChanged;
	}

	public override void Activate()
	{
		lock (_lock)
		{
			if (_isActive)
				return;
			_isActive = true;
			_focus = Focus(_status?.Current);
		}

		_stateStore.StateChanged += OnStateChanged;
		if (_status is not null)
			_status.StatusChanged += OnStatusChanged;
		Update(_stateStore.CurrentState);
		if (_catalog is null && _genusCatalog is not null)
			_ = LoadCatalogAsync(_genusCatalog);
	}

	/// <summary>The genus catalogue, read once (the Exobiology page shares it): then the species names show.</summary>
	internal async Task LoadCatalogAsync(IGenusCatalog catalog)
	{
		try
		{
			var all = await catalog.GetAllAsync().ConfigureAwait(false);
			lock (_lock)
			{
				_catalog = all;
				_speciesKey = null;
			}
			Update(_stateStore.CurrentState);
		}
		catch (Exception ex)
		{
			// Without the catalogue the counts and dots still show
			Trace.WriteLine($"Exobiology popup: reading the genus catalogue failed: {ex.Message}");
		}
	}

	public override void Deactivate()
	{
		lock (_lock)
		{
			if (!_isActive)
				return;
			_isActive = false;
		}

		_stateStore.StateChanged -= OnStateChanged;
		if (_status is not null)
			_status.StatusChanged -= OnStatusChanged;
	}

	public override void Dispose()
	{
		if (_runtime is not null)
			_runtime.Changed -= OnPluginsChanged;
		base.Dispose();
	}

	/// <summary>
	/// Rebuilds the list and the title; posts them only when they changed. Built and posted inside the lock, so a
	/// newer list is never overtaken by an older one.
	/// </summary>
	internal void Update(JournalState state)
	{
		lock (_lock)
		{
			var display = OverlayExplorationDisplay.From(state, _explorerActive, _focus, Species(state));
			var system = OverlaySystemDisplay.From(state, display);
			if (display.Equals(_built) && system == _builtSystem)
				return;

			_built = display;
			_builtSystem = system;
			OnUIThread(() =>
			{
				Exploration = display;
				CurrentSystem = system;
			});
		}
	}

	private void OnStateChanged(object? sender, JournalState state) => Update(state);

	/// <summary>
	/// The species per body; the Exobiology builder (with its predictions) runs again only when the system, its
	/// scans, signals or organic samples changed. Inside the lock.
	/// </summary>
	private IReadOnlyDictionary<int, OverlaySpeciesList>? Species(JournalState state)
	{
		if (_catalog is null || state.CurrentSystemAddress is null)
			return null;

		var key = (state.CurrentSystemAddress, state.Scans.Count, state.FSSSignals.Count, state.SAASignals.Count,
			state.Organics.Count, state.Organics.Count > 0 ? state.Organics[^1] : null);
		if (_species is not null && Equals(key, _speciesKey))
			return _species;

		_speciesKey = key;
		return _species = OverlaySpeciesBuilder.Build(state, _catalog);
	}

	/// <summary>
	/// Status.json changes several times a second while flying: only a new nearby body or the surface scanner
	/// opening or closing rebuilds the list.
	/// </summary>
	private void OnStatusChanged(object? sender, GameStatus status)
	{
		var focus = Focus(status);
		lock (_lock)
		{
			if (focus == _focus)
				return;
			_focus = focus;
		}

		Update(_stateStore.CurrentState);
	}

	/// <summary>The Explorer plugin was loaded or unloaded: the mapping column comes or goes at once.</summary>
	private void OnPluginsChanged(object? sender, EventArgs e)
	{
		var explorer = _runtime?.IsActive(ExplorerPluginKey) == true;
		bool active;
		lock (_lock)
		{
			if (explorer == _explorerActive)
				return;
			_explorerActive = explorer;
			active = _isActive;
		}

		OnUIThread(() =>
		{
			IsExplorerActive = explorer;
			OnPropertyChanged(nameof(EmptyText));
		});
		if (active)
			Update(_stateStore.CurrentState);
	}

	private static OverlayFocus Focus(GameStatus? status) => status is { } current
		? new OverlayFocus(current.BodyName, current.MappingBody)
		: OverlayFocus.None;
}
