using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Threading;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.ViewModels.Exobiology;

public sealed partial class ExobiologyViewModel : LoadableViewModel
{
	private readonly ISettingsStorage _settingsStorage;
	private readonly IGenusCatalog _genusCatalog;
	private readonly IPathFinder _pathFinder;

	private long? _previousSystemAddress;

	// Set while the settings flags are copied: one filter pass afterwards instead of one per flag
	private bool _applyingSettings;

	private IReadOnlyList<OrganicPlanetViewModel> _previousPlanets = [];

	// Rows and cards are rebuilt on every journal line: their open / closed state is kept here
	private readonly HashSet<string> _expandedSignals = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<int> _collapsedPlanets = [];
	private readonly HashSet<int> _collapsedCollected = [];
	private readonly HashSet<int> _collapsedNotCollected = [];

	public BulkObservableCollection<ExobiologyPlanetCardViewModel> Planets { get; } = [];

	/// <summary>"All" and the genera found in the system.</summary>
	public BulkObservableCollection<string> Genera { get; } = [ExobiologyFilter.All];

	public IReadOnlyList<string> Statuses => ExobiologyFilter.Statuses;

	public IReadOnlyList<string> SortOptions => ExobiologyFilter.Sorts;

	public bool HasBiologicalSignals => _previousPlanets.Count > 0;

	public bool HasNoResults => HasBiologicalSignals && Planets.Count == 0;

	[ObservableProperty]
	public partial bool HideExcludedSignals { get; private set; }

	[ObservableProperty]
	public partial bool HidePartialPredictions { get; private set; }

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial string SelectedStatus { get; set; } = ExobiologyFilter.All;

	[ObservableProperty]
	public partial string SelectedGenus { get; set; } = ExobiologyFilter.All;

	[ObservableProperty]
	public partial string SelectedSort { get; set; } = ExobiologyFilter.SortPlanet;

	// Stat tiles (whole system, before the filters)
	[ObservableProperty]
	public partial int PlanetCount { get; private set; }

	[ObservableProperty]
	public partial int SignalCount { get; private set; }

	[ObservableProperty]
	public partial int SpeciesCount { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(SamplesText), nameof(CompletionPercent), nameof(CompletionText),
		nameof(CompletionAngle), nameof(CompletionCaption))]
	public partial int CompletedCount { get; private set; }

	public string SamplesText => $"{CompletedCount} / {SignalCount}";

	public double CompletionPercent => SignalCount <= 0 ? 0 : Math.Min(100, CompletedCount * 100.0 / SignalCount);

	public string CompletionText => $"{Math.Floor(CompletionPercent):0}%";

	/// <summary>Sweep of the completion ring, 0…360°.</summary>
	public double CompletionAngle => CompletionPercent * 3.6;

	public string CompletionCaption => $"{CompletedCount} of {SignalCount} species";

	public ExobiologyViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IGenusCatalog genusCatalog, ISettingsStorage settingsStorage, IPathFinder pathFinder)
		: base(journalLoader, stateStore, memoryCache)
	{
		_genusCatalog = genusCatalog;
		_settingsStorage = settingsStorage;
		_pathFinder = pathFinder;

		_settingsStorage.SettingsSaved += OnSettingsSaved;
		_ = LoadSettingsAsync();
	}

	protected override void OnDispose()
	{
		_settingsStorage.SettingsSaved -= OnSettingsSaved;
		base.OnDispose();
	}

	protected override async Task UpdateFromStateAsync(JournalState state,
		CancellationToken cancellationToken = default)
	{
		// Copy before the first await: the watcher keeps mutating the shared state
		var snapshot = new JournalState
		{
			FSDJump = state.FSDJump,
			Location = state.Location
		};

		foreach (var pair in state.Scans)
			snapshot.Scans.Add(pair.Key, pair.Value);

		foreach (var pair in state.FSSSignals)
			snapshot.FSSSignals.Add(pair.Key, pair.Value);

		foreach (var pair in state.SAASignals)
			snapshot.SAASignals.Add(pair.Key, pair.Value);

		snapshot.Organics.AddRange(state.Organics);

		IReadOnlyList<OrganicPlanetViewModel> planets = [];

		if (snapshot.CurrentSystemAddress is { } address)
		{
			// Seed data: loaded from the database once, then served from memory
			var catalog = await _genusCatalog.GetAllAsync(cancellationToken);

			planets = ExobiologyDisplayBuilder.Build(
				snapshot,
				catalog,
				_previousSystemAddress == address
					? _previousPlanets
					: null);
		}

		cancellationToken.ThrowIfCancellationRequested();

		var newSystem = _previousSystemAddress != snapshot.CurrentSystemAddress;

		await Dispatcher.UIThread.InvokeAsync(() =>
		{
			cancellationToken.ThrowIfCancellationRequested();

			if (newSystem)
			{
				_expandedSignals.Clear();
				_collapsedPlanets.Clear();
				_collapsedCollected.Clear();
				_collapsedNotCollected.Clear();
			}

			Apply(planets);
			_previousSystemAddress = snapshot.CurrentSystemAddress;
		});
	}

	/// <summary>Shows a new build of the system's planets. UI thread only.</summary>
	internal void Apply(IReadOnlyList<OrganicPlanetViewModel> planets)
	{
		_previousPlanets = planets;

		PlanetCount = planets.Count;
		SignalCount = planets.Sum(p => p.SignalCount);
		UpdateSpeciesCount();
		CompletedCount = planets.Sum(p => p.CompletedCount);
		// Same value, other planets: the dependent texts must refresh too
		OnPropertyChanged(nameof(SamplesText));
		OnPropertyChanged(nameof(CompletionText));
		OnPropertyChanged(nameof(CompletionAngle));
		OnPropertyChanged(nameof(CompletionCaption));

		var genera = ExobiologyFilter.Genera(planets);
		if (!genera.SequenceEqual(Genera))
		{
			var selected = SelectedGenus;
			Genera.ReplaceAll(genera);
			SelectedGenus = genera.Contains(selected) ? selected : ExobiologyFilter.All;
		}

		ApplyFilters();
		OnPropertyChanged(nameof(HasBiologicalSignals));
	}

	partial void OnSearchTextChanged(string value) => ApplyFilters();

	partial void OnSelectedStatusChanged(string value) => ApplyFilters();

	// Null while the combo box swaps its items
	partial void OnSelectedGenusChanged(string value) => ApplyFilters();

	partial void OnSelectedSortChanged(string value) => ApplyFilters();

	partial void OnHideExcludedSignalsChanged(bool value)
	{
		if (!_applyingSettings)
			ApplyFilters();
	}

	partial void OnHidePartialPredictionsChanged(bool value)
	{
		// Hidden partial predictions are no species and no value either
		UpdateSpeciesCount();

		if (!_applyingSettings)
			ApplyFilters();
	}

	private void UpdateSpeciesCount()
	{
		var count = 0;
		foreach (var planet in _previousPlanets)
			count += ExobiologyFilter.CountSpecies(planet, HidePartialPredictions);

		SpeciesCount = count;
	}

	private void ApplyFilters()
	{
		var cards = ExobiologyFilter.Apply(_previousPlanets, SearchText, SelectedStatus,
			SelectedGenus ?? ExobiologyFilter.All, SelectedSort, HideExcludedSignals,
			HidePartialPredictions);

		foreach (var card in cards)
		{
			card.IsExpanded = !_collapsedPlanets.Contains(card.BodyId);
			card.IsCollectedExpanded = !_collapsedCollected.Contains(card.BodyId);
			card.IsNotCollectedExpanded = !_collapsedNotCollected.Contains(card.BodyId);
			card.PropertyChanged += OnCardChanged;

			foreach (var row in card.Collected.Concat(card.NotCollected))
			{
				row.IsExpanded = _expandedSignals.Contains(SignalKey(card.BodyId, row));
				row.PropertyChanged += OnRowChanged;
			}
		}

		foreach (var old in Planets)
		{
			old.PropertyChanged -= OnCardChanged;
			foreach (var row in old.Collected.Concat(old.NotCollected))
				row.PropertyChanged -= OnRowChanged;
		}

		Planets.ReplaceAll(cards);
		OnPropertyChanged(nameof(HasNoResults));
	}

	private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is not ExobiologyPlanetCardViewModel card)
			return;

		switch (e.PropertyName)
		{
			case nameof(ExobiologyPlanetCardViewModel.IsExpanded):
				Remember(_collapsedPlanets, card.BodyId, card.IsExpanded);
				break;
			case nameof(ExobiologyPlanetCardViewModel.IsCollectedExpanded):
				Remember(_collapsedCollected, card.BodyId, card.IsCollectedExpanded);
				break;
			case nameof(ExobiologyPlanetCardViewModel.IsNotCollectedExpanded):
				Remember(_collapsedNotCollected, card.BodyId, card.IsNotCollectedExpanded);
				break;
		}
	}

	private static void Remember(HashSet<int> collapsed, int bodyId, bool isExpanded)
	{
		if (isExpanded)
			collapsed.Remove(bodyId);
		else
			collapsed.Add(bodyId);
	}

	private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is not OrganicSignalViewModel row || e.PropertyName != nameof(OrganicSignalViewModel.IsExpanded))
			return;

		var card = Planets.FirstOrDefault(c => c.Collected.Contains(row) || c.NotCollected.Contains(row));
		if (card is null)
			return;

		var key = SignalKey(card.BodyId, row);
		if (row.IsExpanded)
			_expandedSignals.Add(key);
		else
			_expandedSignals.Remove(key);
	}

	private static string SignalKey(int bodyId, OrganicSignalViewModel row) => $"{bodyId}:{row.Key}";

	private void OnSettingsSaved(AppSettings settings)
		=> Dispatcher.UIThread.Post(() => ApplySettings(settings));

	/// <summary>Both flags at once: the cards are rebuilt once per change, not once per flag.</summary>
	internal void ApplySettings(AppSettings settings)
	{
		if (HideExcludedSignals == settings.HideExcludedSignals && HidePartialPredictions == settings.HidePartialPredictions)
			return;

		_applyingSettings = true;
		try
		{
			HideExcludedSignals = settings.HideExcludedSignals;
			HidePartialPredictions = settings.HidePartialPredictions;
		}
		finally
		{
			_applyingSettings = false;
		}

		ApplyFilters();
	}

	private async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			var settings = await _settingsStorage.LoadAsync(_pathFinder.GetConfigPath(), cancellationToken);
			ApplySettings(settings);
		}
		catch (Exception ex)
		{
			// Settings are optional here: keep the default and carry on
			Debug.WriteLine($"Failed to load settings for Exobiology: {ex}");
		}
	}
}
