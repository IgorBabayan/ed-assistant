using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Navigation;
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
	private readonly IExpansionStateStore _expansion;

	private long? _previousSystemAddress;

	// Set while the settings flags are copied: one filter pass afterwards instead of one per flag
	private bool _applyingSettings;

	private IReadOnlyList<OrganicPlanetViewModel> _previousPlanets = [];

	// Rows and cards are rebuilt on every journal line: their open / closed state is kept here, and in
	// the expansion store (one system at a time) so it outlives the page and the run
	private long? _expansionSystem;
	private readonly HashSet<string> _expandedSignals = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _expandedGenera = new(StringComparer.OrdinalIgnoreCase);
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
		IMemoryCache memoryCache, IGenusCatalog genusCatalog, ISettingsStorage settingsStorage, IPathFinder pathFinder,
		IExpansionStateStore expansion)
		: base(journalLoader, stateStore, memoryCache)
	{
		_genusCatalog = genusCatalog;
		_settingsStorage = settingsStorage;
		_pathFinder = pathFinder;
		_expansion = expansion;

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

		await Dispatcher.UIThread.InvokeAsync(() =>
		{
			cancellationToken.ThrowIfCancellationRequested();
			Show(snapshot.CurrentSystemAddress, planets);
		});
	}

	/// <summary>Shows the planets of <paramref name="system"/>; a new system brings its own open / closed buttons. UI thread only.</summary>
	internal void Show(long? system, IReadOnlyList<OrganicPlanetViewModel> planets)
	{
		if (system != _previousSystemAddress)
			RestoreExpansion(system);

		Apply(planets);
		_previousSystemAddress = system;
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
			// Nothing collected: the group stays closed, and that is not remembered, so it opens with the first sample
			card.IsCollectedExpanded = card.HasCollected && !_collapsedCollected.Contains(card.BodyId);
			card.IsNotCollectedExpanded = !_collapsedNotCollected.Contains(card.BodyId);
			card.PropertyChanged += OnCardChanged;

			foreach (var row in card.Collected.Concat(card.NotCollected))
			{
				row.IsExpanded = _expandedSignals.Contains(SignalKey(card.BodyId, row));
				row.PropertyChanged += OnRowChanged;
			}

			// The groups belong to the card and go with it: nothing to detach later
			WatchGroups(card.BodyId, CollectedPart, card.CollectedRows);
			WatchGroups(card.BodyId, NotCollectedPart, card.NotCollectedRows);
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
				Remember(_collapsedPlanets, PlanetPart, card.BodyId, card.IsExpanded);
				break;
			case nameof(ExobiologyPlanetCardViewModel.IsCollectedExpanded):
				Remember(_collapsedCollected, CollectedPart, card.BodyId, card.IsCollectedExpanded);
				break;
			case nameof(ExobiologyPlanetCardViewModel.IsNotCollectedExpanded):
				Remember(_collapsedNotCollected, NotCollectedPart, card.BodyId, card.IsNotCollectedExpanded);
				break;
		}
	}

	private void Remember(HashSet<int> collapsed, string part, int bodyId, bool isExpanded)
	{
		var changed = isExpanded ? collapsed.Remove(bodyId) : collapsed.Add(bodyId);
		if (changed && _expansionSystem is { } system)
			_expansion.SetExpanded(ExpansionKey(system, part, bodyId.ToString(CultureInfo.InvariantCulture)), isExpanded, defaultValue: true);
	}

	private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is not OrganicSignalViewModel row || e.PropertyName != nameof(OrganicSignalViewModel.IsExpanded))
			return;

		var card = Planets.FirstOrDefault(c => c.Collected.Contains(row) || c.NotCollected.Contains(row));
		if (card is null)
			return;

		RememberOpened(_expandedSignals, SignalPart, SignalKey(card.BodyId, row), row.IsExpanded);
	}

	private void WatchGroups(int bodyId, string section, IReadOnlyList<object> rows)
	{
		foreach (var row in rows)
		{
			if (row is not ExobiologySpeciesGroupViewModel group)
				continue;

			var key = GenusKey(bodyId, section, group);
			group.IsExpanded = _expandedGenera.Contains(key);
			group.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(ExobiologySpeciesGroupViewModel.IsExpanded))
					RememberOpened(_expandedGenera, GenusPart, key, group.IsExpanded);
			};
		}
	}

	private void RememberOpened(HashSet<string> expanded, string part, string key, bool isExpanded)
	{
		var changed = isExpanded ? expanded.Add(key) : expanded.Remove(key);
		if (changed && _expansionSystem is { } system)
			_expansion.SetExpanded(ExpansionKey(system, part, key), isExpanded, defaultValue: false);
	}

	private static string GenusKey(int bodyId, string section, ExobiologySpeciesGroupViewModel group) =>
		$"{bodyId}:{section}:{group.Key}";

	private static string SignalKey(int bodyId, OrganicSignalViewModel row) => $"{bodyId}:{row.Key}";

	// Planet cards and their sections start open, species rows and the groups of one genus closed
	internal const string PlanetPart = "planet";
	internal const string CollectedPart = "collected";
	internal const string NotCollectedPart = "not-collected";
	internal const string SignalPart = "signal";
	internal const string GenusPart = "genus";

	private const string ExpansionPrefix = "exobiology/";

	private static string SystemPrefix(long system) => $"{ExpansionPrefix}{system.ToString(CultureInfo.InvariantCulture)}/";

	/// <summary>"exobiology/&lt;system&gt;/planet/3": one button of one card, kept in the expansion store.</summary>
	internal static string ExpansionKey(long system, string part, string id) => $"{SystemPrefix(system)}{part}/{id}";

	/// <summary>
	/// Loads the open / closed buttons of <paramref name="system"/> (the commander arrived there, or the app started
	/// in it) and forgets the other systems': a new system starts with everything at its default. UI thread only.
	/// </summary>
	private void RestoreExpansion(long? system)
	{
		_expandedSignals.Clear();
		_expandedGenera.Clear();
		_collapsedPlanets.Clear();
		_collapsedCollected.Clear();
		_collapsedNotCollected.Clear();
		_expansionSystem = system;

		if (system is not { } address)
			return;

		var prefix = SystemPrefix(address);
		_expansion.Forget(ExpansionPrefix, keepPrefix: prefix);

		foreach (var (key, isExpanded) in _expansion.GetAll(prefix))
		{
			var rest = key.AsSpan(prefix.Length);
			var slash = rest.IndexOf('/');
			if (slash <= 0)
				continue;

			var part = rest[..slash];
			var id = rest[(slash + 1)..];
			if (part.SequenceEqual(SignalPart))
			{
				if (isExpanded)
					_expandedSignals.Add(id.ToString());
				continue;
			}

			if (part.SequenceEqual(GenusPart))
			{
				if (isExpanded)
					_expandedGenera.Add(id.ToString());
				continue;
			}

			if (isExpanded || !int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bodyId))
				continue;

			if (part.SequenceEqual(PlanetPart))
				_collapsedPlanets.Add(bodyId);
			else if (part.SequenceEqual(CollectedPart))
				_collapsedCollected.Add(bodyId);
			else if (part.SequenceEqual(NotCollectedPart))
				_collapsedNotCollected.Add(bodyId);
		}
	}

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
