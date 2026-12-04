using Avalonia.Threading;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Presentation.Helpers.Ships;

namespace ED.Assistant.Presentation.ViewModels.Ships;

/// <summary>
/// The Ship page: the ship flown (value, rebuy, jump range, modules with their engineering) and the
/// stored ships. Rebuilt only when a new Loadout or a fleet change arrives; every other journal line
/// is skipped by reference.
/// </summary>
public partial class ShipViewModel : LoadableViewModel
{
	private readonly IUrlLauncher _launcher;

	// Replaced only when a Loadout or fleet event arrives; skip rebuilds for every other line
	private volatile ShipLoadout? _lastShip;
	private volatile ShipFleet? _lastFleet;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(OpenEdsyCommand), nameof(OpenCoriolisCommand))]
	public partial ShipDisplay Display { get; private set; } = ShipDisplay.Empty;

	[ObservableProperty]
	public partial IReadOnlyList<ModuleGroupRow> ModuleGroups { get; private set; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasFleet))]
	public partial IReadOnlyList<FleetRow> Fleet { get; private set; } = [];

	[ObservableProperty]
	public partial string FleetSummary { get; private set; } = string.Empty;

	public bool HasFleet => Fleet.Count > 0;

	public ShipViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IUrlLauncher launcher) : base(journalLoader, stateStore, memoryCache)
	{
		_launcher = launcher;
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var ship = state.Ship;
		var fleet = state.Fleet;
		if (ReferenceEquals(ship, _lastShip) && ReferenceEquals(fleet, _lastFleet))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		// Built here (off the UI thread), only assigned there
		var display = ShipDisplay.From(ship);
		var groups = ShipDisplay.Groups(ship);
		var rows = ShipDisplay.Fleet(fleet, ship?.ShipId, DateTime.UtcNow);
		var summary = ShipDisplay.FleetSummary(fleet, ship?.ShipId);

		await Dispatcher.UIThread.InvokeAsync(() => Apply(ship, fleet, display, groups, rows, summary));
	}

	/// <summary>Shows <paramref name="ship"/> and <paramref name="fleet"/>. Tests call it directly.</summary>
	internal void Apply(ShipLoadout? ship, ShipFleet fleet, DateTime utcNow) => Apply(ship, fleet,
		ShipDisplay.From(ship), ShipDisplay.Groups(ship), ShipDisplay.Fleet(fleet, ship?.ShipId, utcNow),
		ShipDisplay.FleetSummary(fleet, ship?.ShipId));

	private void Apply(ShipLoadout? ship, ShipFleet fleet, ShipDisplay display, IReadOnlyList<ModuleGroupRow> groups,
		IReadOnlyList<FleetRow> rows, string summary)
	{
		// First: the planner buttons read it when Display tells them to re-check
		_lastShip = ship;
		_lastFleet = fleet;
		Display = display;
		ModuleGroups = groups;
		Fleet = rows;
		FleetSummary = summary;
	}

	private bool CanOpenPlanner() => _lastShip is not null;

	/// <summary>Opens the ship in EDSY: the loadout travels in the link, nothing is uploaded.</summary>
	[RelayCommand(CanExecute = nameof(CanOpenPlanner))]
	private void OpenEdsy()
	{
		if (_lastShip is { } ship)
			_launcher.Open(LoadoutExport.EdsyUrl(ship.Source));
	}

	/// <summary>Opens the ship in Coriolis.</summary>
	[RelayCommand(CanExecute = nameof(CanOpenPlanner))]
	private void OpenCoriolis()
	{
		if (_lastShip is { } ship)
			_launcher.Open(LoadoutExport.CoriolisUrl(ship.Source));
	}
}
