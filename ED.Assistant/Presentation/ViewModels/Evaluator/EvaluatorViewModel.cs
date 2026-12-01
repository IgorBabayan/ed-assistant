using Avalonia.Threading;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Data.Repository;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Evaluator;
using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;
using Microsoft.Extensions.DependencyInjection;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Presentation.ViewModels.Evaluator;

/// <summary>
/// Unsold exobiology data: species with all three samples taken (from the database) and, for the
/// current system, the species still being sampled. Only collected species count in the values.
/// </summary>
public sealed partial class EvaluatorViewModel : LoadableViewModel
{
	private readonly IServiceScopeFactory _scopeFactory;
	private readonly IEvaluatorImportService _importService;
	private readonly IEvaluatorSyncService _syncService;
	private readonly IGenusCatalog _genusCatalog;

	// Unsold rows change only on sync, sale or import: the database is not read for every journal line
	private volatile bool _databaseChanged = true;
	private IReadOnlyList<EvaluatorRowViewModel> _collected = [];
	private IReadOnlyList<EvaluatorRowViewModel> _rows = [];
	private IReadOnlyDictionary<int, Genus> _catalog = new Dictionary<int, Genus>();
	private long? _systemAddress;
	private ScanEvent[] _scans = [];

	public BulkObservableCollection<EvaluatorRowViewModel> Items { get; } = [];

	public IReadOnlyList<string> SortOptions => EvaluatorRows.Sorts;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsAllFilter), nameof(IsCollectedFilter), nameof(IsInProgressFilter))]
	public partial string SelectedFilter { get; set; } = EvaluatorRows.FilterAll;

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial string SelectedSort { get; set; } = EvaluatorRows.SortTotal;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelection))]
	public partial EvaluatorRowViewModel? SelectedRow { get; set; }

	/// <summary>Spawn rules of the selected species.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelectedRules))]
	public partial IReadOnlyList<OrganicSpawnRuleViewModel> SelectedRules { get; private set; } = [];

	public bool HasSelectedRules => SelectedRules.Count > 0;

	// Summary tiles
	[ObservableProperty]
	public partial int SpeciesCount { get; private set; }

	[ObservableProperty]
	public partial int CollectedCount { get; private set; }

	[ObservableProperty]
	public partial int InProgressCount { get; private set; }

	[ObservableProperty]
	public partial string SamplesText { get; private set; } = "0 / 0";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SamplesAngle), nameof(SamplesPercentText))]
	public partial double SamplesPercent { get; private set; }

	[ObservableProperty]
	public partial string BaseValueText { get; private set; } = "—";

	[ObservableProperty]
	public partial string BonusText { get; private set; } = "—";

	[ObservableProperty]
	public partial string TotalText { get; private set; } = "—";

	[ObservableProperty]
	public partial int FirstFootStepCount { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasImportMessage))]
	public partial string? ImportMessage { get; set; }

	[ObservableProperty]
	public partial bool IsImportError { get; set; }

	public bool HasImportMessage => ImportMessage is not null;

	public bool HasItems => Items.Count > 0;

	public bool HasSelection => SelectedRow is not null;

	public bool IsAllFilter => SelectedFilter == EvaluatorRows.FilterAll;
	public bool IsCollectedFilter => SelectedFilter == EvaluatorRows.FilterCollected;
	public bool IsInProgressFilter => SelectedFilter == EvaluatorRows.FilterInProgress;

	public string SpeciesCaption => $"{CollectedCount} collected • {InProgressCount} in progress";

	public string AllFilterText => $"All ({SpeciesCount})";
	public string CollectedFilterText => $"Collected ({CollectedCount})";
	public string InProgressFilterText => $"In progress ({InProgressCount})";

	/// <summary>Sweep of the samples ring, 0…360°.</summary>
	public double SamplesAngle => SamplesPercent * 3.6;

	public string SamplesPercentText => $"{Math.Floor(SamplesPercent):0}%";

	public EvaluatorViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IServiceScopeFactory scopeFactory, IEvaluatorImportService importService,
		IEvaluatorSyncService syncService, IGenusCatalog genusCatalog)
		: base(journalLoader, stateStore, memoryCache)
	{
		_scopeFactory = scopeFactory;
		_importService = importService;
		_syncService = syncService;
		_genusCatalog = genusCatalog;
		_syncService.DataChanged += OnDataChanged;

		// An import writes to the DB without touching the journal state, so StateChanged won't fire
		_importService.Imported += OnImported;
	}

	protected override void OnDispose()
	{
		_importService.Imported -= OnImported;
		_syncService.DataChanged -= OnDataChanged;
		base.OnDispose();
	}

	protected override async Task UpdateFromStateAsync(JournalState state,
		CancellationToken cancellationToken = default)
	{
		// Copy what is needed before the first await: the watcher keeps changing the shared state
		var snapshot = new JournalState { FSDJump = state.FSDJump, Location = state.Location };
		snapshot.Organics.AddRange(state.Organics);
		foreach (var pair in state.Scans)
			snapshot.Scans.Add(pair.Key, pair.Value);

		var catalog = await _genusCatalog.GetAllAsync(cancellationToken);

		var collected = _collected;
		if (_databaseChanged)
		{
			_databaseChanged = false;
			collected = await LoadCollectedAsync(cancellationToken);
		}

		var inProgress = EvaluatorRows.InProgress(snapshot, catalog);
		cancellationToken.ThrowIfCancellationRequested();

		await Dispatcher.UIThread.InvokeAsync(() =>
		{
			_catalog = catalog.GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.First());
			_systemAddress = snapshot.CurrentSystemAddress;
			_scans = [.. snapshot.Scans.Values.Where(s => s.SystemAddress == _systemAddress)];
			Apply(collected, inProgress);
		});
	}

	/// <summary>Shows collected and in-progress rows. UI thread only.</summary>
	internal void Apply(IReadOnlyList<EvaluatorRowViewModel> collected, IReadOnlyList<EvaluatorRowViewModel> inProgress)
	{
		_collected = collected;
		_rows = [.. collected, .. inProgress];

		CollectedCount = collected.Count;
		InProgressCount = inProgress.Count;
		SpeciesCount = _rows.Count;
		FirstFootStepCount = collected.Count(r => r.HasBonus);

		var taken = _rows.Sum(r => Math.Min(r.Samples, EvaluatorRows.SamplesPerSpecies));
		var needed = _rows.Count * EvaluatorRows.SamplesPerSpecies;
		SamplesText = $"{taken} / {needed}";
		SamplesPercent = needed == 0 ? 0 : taken * 100.0 / needed;

		// Values: collected species only, the others aren't worth anything yet
		BaseValueText = Compact(collected.Sum(r => r.BaseValue));
		BonusText = Compact(collected.Sum(r => r.Bonus));
		TotalText = Compact(collected.Sum(r => r.Total));

		OnPropertyChanged(nameof(SpeciesCaption));
		OnPropertyChanged(nameof(AllFilterText));
		OnPropertyChanged(nameof(CollectedFilterText));
		OnPropertyChanged(nameof(InProgressFilterText));

		ApplyFilters();
	}

	partial void OnSelectedFilterChanged(string value) => ApplyFilters();

	partial void OnSearchTextChanged(string value) => ApplyFilters();

	partial void OnSelectedSortChanged(string value) => ApplyFilters();

	partial void OnSelectedRowChanged(EvaluatorRowViewModel? value) => SelectedRules = BuildRules(value);

	[RelayCommand]
	private void ShowFilter(string? filter) =>
		SelectedFilter = filter is EvaluatorRows.FilterCollected or EvaluatorRows.FilterInProgress
			? filter
			: EvaluatorRows.FilterAll;

	[RelayCommand]
	private void DismissImportMessage() => ImportMessage = null;

	private void ApplyFilters()
	{
		var selected = SelectedRow?.Key;
		var rows = EvaluatorRows.Apply(_rows, SelectedFilter, SearchText, SelectedSort);

		Items.ReplaceAll(rows);
		SelectedRow = rows.FirstOrDefault(r => r.Key == selected) ?? rows.FirstOrDefault();
		OnPropertyChanged(nameof(HasItems));
	}

	private IReadOnlyList<OrganicSpawnRuleViewModel> BuildRules(EvaluatorRowViewModel? row)
	{
		if (row?.GenusId is not { } id || !_catalog.TryGetValue(id, out var genus))
			return [];

		// The body is known for the current system only; elsewhere the rules are listed as they are
		var body = row.SystemAddress == _systemAddress && row.BodyId is { } bodyId
			? _scans.FirstOrDefault(s => s.BodyId == bodyId)
			: null;

		return BiologyRuleDisplayBuilder.Build(genus, body, _scans, isConfirmed: row.IsCollected);
	}

	private async Task<IReadOnlyList<EvaluatorRowViewModel>> LoadCollectedAsync(CancellationToken cancellationToken)
	{
		// Microsoft.Data.Sqlite executes "async" queries synchronously: keep the DB work off the UI thread
		return await Task.Run(async () =>
		{
			using var scope = _scopeFactory.CreateScope();
			var repository = scope.ServiceProvider.GetRequiredService<IRepository<EvaluatorEntity>>();

			// The IsActive query filter hides sold rows: what is left is what the commander carries
			var rows = await repository.AsNoTracking()
				.Include(x => x.Genus)
				.ToListAsync(cancellationToken);

			return rows.Select(EvaluatorRows.FromEntity).ToArray();
		}, cancellationToken);
	}

	private void OnDataChanged(object? sender, EventArgs e)
	{
		_databaseChanged = true;
		Invalidate();
	}

	private void OnImported(object? sender, EvaluatorImportResult result)
	{
		RunOnUIThread(() =>
		{
			IsImportError = !result.IsSuccess;
			ImportMessage = !result.IsSuccess
				? $"Import failed: {result.Error}"
				: result.Added > 0
					? $"Imported {result.Added} new unsold samples from {result.Folder}"
					: $"No new unsold samples in {result.Folder}";
		});

		if (result.IsSuccess)
		{
			_databaseChanged = true;
			Invalidate();
		}
	}

	private static string Compact(decimal value) => value > 0 ? value.ToCompact() : "—";
}
