using Avalonia.Threading;
using ED.Assistant.Domain.Odyssey;
using ED.Assistant.Presentation.Helpers.Gear;

namespace ED.Assistant.Presentation.ViewModels.Gear;

/// <summary>
/// The Suits &amp; weapons page: the loadout worn, every suit and weapon seen in the journals with
/// what its next class costs, and an upgrade planner against the Ship Locker. Rebuilt only when
/// the gear or the Ship Locker change (both compared by reference).
/// </summary>
public partial class GearViewModel : LoadableViewModel
{
	private volatile OdysseyGear? _lastGear;
	private volatile ShipLockerEvent? _lastLocker;
	private IReadOnlyDictionary<string, int>? _locker;
	private OdysseyGear _gear = OdysseyGear.Empty;

	[ObservableProperty]
	public partial GearDisplay Display { get; private set; } = GearDisplay.Empty;

	/// <summary>The row the planner shows.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelection))]
	public partial GearRow? SelectedRow { get; set; }

	/// <summary>The classes the selected item can be taken to.</summary>
	[ObservableProperty]
	public partial IReadOnlyList<int> TargetClasses { get; private set; } = [];

	[ObservableProperty]
	public partial int TargetClass { get; set; }

	[ObservableProperty]
	public partial IReadOnlyList<MaterialNeedRow> Plan { get; private set; } = [];

	[ObservableProperty]
	public partial string PlanSummary { get; private set; } = string.Empty;

	public bool HasSelection => SelectedRow is not null;

	public GearViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore, IMemoryCache memoryCache)
		: base(journalLoader, stateStore, memoryCache)
	{
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var gear = state.Gear;
		var locker = state.ShipLocker;
		if (ReferenceEquals(gear, _lastGear) && ReferenceEquals(locker, _lastLocker))
			return;

		cancellationToken.ThrowIfCancellationRequested();
		var counts = GearDisplay.Locker(locker);
		var display = GearDisplay.From(gear, counts);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(gear, locker, counts, display));
	}

	/// <summary>Shows the given gear and locker. Tests call it directly.</summary>
	internal void Apply(OdysseyGear gear, ShipLockerEvent? locker)
	{
		var counts = GearDisplay.Locker(locker);
		Apply(gear, locker, counts, GearDisplay.From(gear, counts));
	}

	private void Apply(OdysseyGear gear, ShipLockerEvent? locker, IReadOnlyDictionary<string, int>? counts, GearDisplay display)
	{
		_gear = gear;
		_locker = counts;
		var selectedId = SelectedRow?.Id;
		Display = display;
		// Keep the planner on the same item (a new row object after an upgrade or a new locker)
		SelectedRow = selectedId is { } id ? display.Rows.FirstOrDefault(r => r.Id == id) : null;
		_lastGear = gear;
		_lastLocker = locker;
	}

	partial void OnSelectedRowChanged(GearRow? value)
	{
		if (value is null || _gear.Find(value.Id) is not { CanUpgrade: true } item)
		{
			TargetClasses = [];
			TargetClass = 0;
			UpdatePlan();
			return;
		}

		var keep = TargetClass;
		TargetClasses = [.. Enumerable.Range(item.Class + 1, OdysseyCatalog.MaxGrade - item.Class)];
		TargetClass = keep > item.Class && keep <= OdysseyCatalog.MaxGrade ? keep : item.Class + 1;
		UpdatePlan();
	}

	partial void OnTargetClassChanged(int value) => UpdatePlan();

	private void UpdatePlan()
	{
		if (SelectedRow is null || _gear.Find(SelectedRow.Id) is not { } item || TargetClass <= item.Class)
		{
			Plan = [];
			PlanSummary = SelectedRow is null ? string.Empty : SelectedRow.NextUpgrade;
			return;
		}

		Plan = GearDisplay.Plan(item, TargetClass, _locker);
		PlanSummary = _locker is null
			? "The Ship Locker hasn't been read yet: log in to the game with ED Assistant running."
			: GearDisplay.PlanSummary(Plan);
	}
}
