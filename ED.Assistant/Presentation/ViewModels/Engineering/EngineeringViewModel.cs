using System.Globalization;
using ED.Assistant.Application.Engineering;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Presentation.Collections;

namespace ED.Assistant.Presentation.ViewModels.Engineering;

/// <summary>
/// Engineering page: a shopping list of blueprint grades and experimental effects, the materials
/// it needs against the live material counts, and material trader swaps for what's missing.
/// The plan is a few dozen materials, so it is rebuilt on the UI thread whenever the list or the
/// counts change; the counts are an immutable inventory, so an unchanged one costs one compare.
/// Each goal also says which engineer crafts it, from the engineers the commander has unlocked
/// (an immutable roster too: compared by reference).
/// </summary>
public partial class EngineeringViewModel : LoadableViewModel
{
	private readonly IEngineeringPlanStore _store;
	private readonly List<EngineeringGoal> _goals;
	private MaterialInventory _inventory = MaterialInventory.Unknown;
	private EngineerRoster _engineers = EngineerRoster.Empty;

	public IReadOnlyList<string> Modules { get; } = EngineeringCatalog.Modules.Select(m => m.Name).ToArray();

	[ObservableProperty]
	public partial string? SelectedModule { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasBlueprints))]
	public partial IReadOnlyList<CatalogOption> BlueprintOptions { get; private set; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(AddBlueprintCommand))]
	public partial CatalogOption? SelectedBlueprint { get; set; }

	[ObservableProperty]
	public partial IReadOnlyList<int> Grades { get; private set; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(AddBlueprintCommand))]
	[NotifyPropertyChangedFor(nameof(AddBlueprintText))]
	public partial int SelectedGrade { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasExperimentals))]
	public partial IReadOnlyList<CatalogOption> ExperimentalOptions { get; private set; } = [];

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(AddExperimentalCommand))]
	public partial CatalogOption? SelectedExperimental { get; set; }

	public bool HasBlueprints => BlueprintOptions.Count > 0;
	public bool HasExperimentals => ExperimentalOptions.Count > 0;

	/// <summary>"Add grades 1–5".</summary>
	public string AddBlueprintText => SelectedGrade <= 1
		? "Add grade 1"
		: $"Add grades 1–{SelectedGrade.ToString(CultureInfo.InvariantCulture)}";

	public BulkObservableCollection<GoalRow> Goals { get; } = [];
	public BulkObservableCollection<NeedRow> Needs { get; } = [];
	public BulkObservableCollection<TradeRow> Trades { get; } = [];

	[ObservableProperty]
	public partial bool HasGoals { get; private set; }

	[ObservableProperty]
	public partial bool HasTrades { get; private set; }

	/// <summary>Every material on the list is held.</summary>
	[ObservableProperty]
	public partial bool IsReady { get; private set; }

	/// <summary>"14 materials · 5 missing · 3 trades".</summary>
	[ObservableProperty]
	public partial string Summary { get; private set; } = string.Empty;

	/// <summary>"Still to collect after trading: …" or empty when trades cover everything.</summary>
	[ObservableProperty]
	public partial string StillMissing { get; private set; } = string.Empty;

	[ObservableProperty]
	public partial bool IsInventoryKnown { get; private set; }

	public EngineeringViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IEngineeringPlanStore store) : base(journalLoader, stateStore, memoryCache)
	{
		_store = store;
		_goals = [.. store.Load()];
		SelectedModule = Modules.FirstOrDefault();
		Replan();
	}

	protected override Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var inventory = state.Inventory;
		if (!ReferenceEquals(inventory, _inventory))
			RunOnUIThread(() => ApplyInventory(inventory));
		var engineers = state.Engineers;
		if (!ReferenceEquals(engineers, _engineers))
			RunOnUIThread(() => ApplyEngineers(engineers));
		return Task.CompletedTask;
	}

	/// <summary>New engineer progress: the goals say again where they can be crafted. UI thread only.</summary>
	internal void ApplyEngineers(EngineerRoster engineers)
	{
		_engineers = engineers;
		Replan();
	}

	/// <summary>New material counts. UI thread only.</summary>
	internal void ApplyInventory(MaterialInventory inventory)
	{
		_inventory = inventory;
		IsInventoryKnown = inventory.IsKnown;
		Replan();
	}

	partial void OnSelectedModuleChanged(string? value)
	{
		var module = EngineeringCatalog.FindModule(value);

		BlueprintOptions = module?.BlueprintKeys
			.Select(EngineeringCatalog.FindBlueprint)
			.OfType<Blueprint>()
			.Select(b => new CatalogOption(b.Key, b.Name, b.MaxGrade, string.Empty))
			.OrderBy(o => o.Name, StringComparer.Ordinal)
			.ToArray() ?? [];
		SelectedBlueprint = BlueprintOptions.FirstOrDefault();

		ExperimentalOptions = module?.ExperimentalKeys
			.Select(EngineeringCatalog.FindExperimental)
			.OfType<Experimental>()
			.Select(e => new CatalogOption(e.Key, e.Name, 1, e.Description))
			.OrderBy(o => o.Name, StringComparer.Ordinal)
			.ToArray() ?? [];
		SelectedExperimental = ExperimentalOptions.FirstOrDefault();
	}

	partial void OnSelectedBlueprintChanged(CatalogOption? value)
	{
		Grades = value is null ? [] : Enumerable.Range(1, value.MaxGrade).ToArray();
		SelectedGrade = value?.MaxGrade ?? 0;
	}

	private bool CanAddBlueprint() => SelectedModule is not null && SelectedBlueprint is not null &&
	                                  SelectedGrade >= 1 && SelectedGrade <= SelectedBlueprint.MaxGrade;

	/// <summary>Grades 1 to the selected one, each with its default rolls; grades already listed stay as they are.</summary>
	[RelayCommand(CanExecute = nameof(CanAddBlueprint))]
	private void AddBlueprint()
	{
		if (!CanAddBlueprint())
			return;

		var module = SelectedModule!;
		var key = SelectedBlueprint!.Key;
		for (var grade = 1; grade <= SelectedGrade; grade++)
		{
			if (!_goals.Any(g => g.Module == module && g.Blueprint == key && g.Grade == grade))
				_goals.Add(EngineeringGoal.ForBlueprint(module, key, grade, EngineeringGoal.DefaultRolls(grade)));
		}
		Changed();
	}

	private bool CanAddExperimental() => SelectedModule is not null && SelectedExperimental is not null;

	[RelayCommand(CanExecute = nameof(CanAddExperimental))]
	private void AddExperimental()
	{
		if (!CanAddExperimental())
			return;

		var module = SelectedModule!;
		var key = SelectedExperimental!.Key;
		if (!_goals.Any(g => g.Module == module && g.Experimental == key))
			_goals.Add(EngineeringGoal.ForExperimental(module, key));
		Changed();
	}

	[RelayCommand]
	private void IncreaseRolls(GoalRow? row) => ChangeRolls(row, +1);

	[RelayCommand]
	private void DecreaseRolls(GoalRow? row) => ChangeRolls(row, -1);

	[RelayCommand]
	private void RemoveGoal(GoalRow? row)
	{
		if (row is not null && _goals.RemoveAll(g => g.Id == row.Id) > 0)
			Changed();
	}

	[RelayCommand]
	private void ClearGoals()
	{
		if (_goals.Count == 0)
			return;
		_goals.Clear();
		Changed();
	}

	private void ChangeRolls(GoalRow? row, int delta)
	{
		var index = row is null ? -1 : _goals.FindIndex(g => g.Id == row.Id);
		if (index < 0)
			return;

		// At least one roll; an experimental is applied once
		var goal = _goals[index];
		var rolls = goal.Experimental is not null ? 1 : Math.Clamp(goal.Rolls + delta, 1, 99);
		if (rolls == goal.Rolls)
			return;

		_goals[index] = goal with { Rolls = rolls };
		Changed();
	}

	private void Changed()
	{
		_store.Save(_goals);
		Replan();
	}

	private void Replan()
	{
		var plan = EngineeringPlanner.Plan(_goals, _inventory);

		Goals.ReplaceAll(_goals
			.OrderBy(g => g.Module, StringComparer.Ordinal)
			.ThenBy(g => g.Experimental is not null)
			.ThenBy(g => g.Blueprint, StringComparer.Ordinal)
			.ThenBy(g => g.Grade)
			.Select(g => GoalRow.From(g, _engineers)));
		Needs.ReplaceAll(plan.Needs.Select(NeedRow.From));
		Trades.ReplaceAll(plan.Trades.Select(TradeRow.From));

		HasGoals = _goals.Count > 0;
		HasTrades = plan.Trades.Count > 0;
		IsReady = plan.IsReady;

		var missing = plan.Needs.Count(n => !n.IsCovered);
		Summary = plan.Needs.Count == 0
			? string.Empty
			: $"{Count(plan.Needs.Count, "material")} · {missing.ToString(CultureInfo.InvariantCulture)} missing · {Count(plan.Trades.Count, "trade")}";
		StillMissing = plan.StillMissing.Count == 0
			? string.Empty
			: "Still to collect after trading: " + string.Join(", ",
				plan.StillMissing.Select(n => $"{n.Missing.ToString(CultureInfo.InvariantCulture)} {n.Material.Name}"));
	}

	private static string Count(int count, string noun) =>
		count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");
}
