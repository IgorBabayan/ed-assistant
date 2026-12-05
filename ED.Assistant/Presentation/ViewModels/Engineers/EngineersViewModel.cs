using Avalonia.Threading;
using ED.Assistant.Application.Engineering;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Ranks;
using ED.Assistant.Presentation.Helpers.Engineers;

namespace ED.Assistant.Presentation.ViewModels.Engineers;

/// <summary>
/// The Engineers &amp; ranks page: the commander's ranks with the way to the next, superpower
/// reputation, and every engineer (where they are, how far the commander is with them, and which
/// goals of the Engineering page they craft). Rebuilt only when the ranks, the engineers or the
/// engineering plan change: all three are immutable and compared by reference.
/// </summary>
public partial class EngineersViewModel : LoadableViewModel
{
	private readonly IEngineeringPlanStore _plan;

	private volatile CommanderRanks? _lastRanks;
	private volatile EngineerRoster? _lastRoster;
	private volatile IReadOnlyList<EngineeringGoal>? _lastPlan;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Engineers))]
	public partial EngineersDisplay Display { get; private set; } = EngineersDisplay.Empty;

	/// <summary>Ship engineers, or the on-foot ones (Odyssey) when <see cref="ShowOnFoot"/>.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Engineers))]
	public partial bool ShowOnFoot { get; set; }

	public IReadOnlyList<EngineerRow> Engineers => ShowOnFoot ? Display.OnFootEngineers : Display.ShipEngineers;

	public EngineersViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IEngineeringPlanStore plan) : base(journalLoader, stateStore, memoryCache)
	{
		_plan = plan;
		_plan.Changed += OnPlanChanged;
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var ranks = state.CommanderRanks;
		var roster = state.Engineers;
		var plan = _plan.Load();
		if (ReferenceEquals(ranks, _lastRanks) && ReferenceEquals(roster, _lastRoster) && ReferenceEquals(plan, _lastPlan))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = EngineersDisplay.From(ranks, roster, plan);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(ranks, roster, plan, display));
	}

	/// <summary>Shows the given state. Tests call it directly.</summary>
	internal void Apply(CommanderRanks ranks, EngineerRoster roster, IReadOnlyList<EngineeringGoal> plan) =>
		Apply(ranks, roster, plan, EngineersDisplay.From(ranks, roster, plan));

	private void Apply(CommanderRanks ranks, EngineerRoster roster, IReadOnlyList<EngineeringGoal> plan, EngineersDisplay display)
	{
		Display = display;
		_lastRanks = ranks;
		_lastRoster = roster;
		_lastPlan = plan;
	}

	[RelayCommand]
	private void ShowShip() => ShowOnFoot = false;

	[RelayCommand]
	private void ShowOnFootEngineers() => ShowOnFoot = true;

	// The plan changed on the Engineering page: the "your plan" column follows
	private void OnPlanChanged(object? sender, EventArgs e) => Invalidate();

	protected override void OnDispose()
	{
		_plan.Changed -= OnPlanChanged;
		base.OnDispose();
	}
}
