using Avalonia.Threading;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Journal;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Journal;

/// <summary>A group chip of the Journal page: "Organic 2".</summary>
public sealed partial class JournalCategoryViewModel(string key, MaterialIconKind icon) : ObservableObject
{
	public string Key { get; } = key;
	public MaterialIconKind Icon { get; } = icon;

	[ObservableProperty]
	public partial int Count { get; set; }

	[ObservableProperty]
	public partial bool IsSelected { get; set; }
}

/// <summary>
/// The Journal page: the raw lines of the loaded journals (bounded by <see cref="JournalLog.Capacity"/>),
/// filtered and searched, with the selected line's summary, values and JSON beside them.
/// </summary>
public sealed partial class JournalViewModel : LoadableViewModel
{
	private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

	// A small batch is inserted row by row; a big one (or a reset) replaces the list in one go
	private const int IncrementalLimit = 64;

	// UI thread only: every retained line, file order
	private readonly List<JournalEntryViewModel> _allEntries = [];
	private readonly Dictionary<string, int> _eventCounts = new(StringComparer.OrdinalIgnoreCase);

	// Chip counts for _filter: recounted on a rebuild, then kept up to date row by row,
	// so a new line costs O(batch) instead of re-filtering every retained line
	private readonly Dictionary<string, int> _categoryCounts = new(StringComparer.Ordinal);
	private int _matchCount;
	private int _rebuilds;

	private JournalFilter _filter = JournalFilter.Empty;
	private CancellationTokenSource? _searchCts;

	// Serialized by LoadableViewModel
	private JournalLog? _currentLog;
	private long _lastSequence;

	/// <summary>Key of the JSON block's expand / collapse button in the expansion store.</summary>
	internal const string JsonExpansionKey = "journal/json";

	private readonly IExpansionStateStore _expansion;

	public JournalViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IExpansionStateStore expansion) : base(journalLoader, stateStore, memoryCache)
	{
		_expansion = expansion;
		IsJsonExpanded = expansion.IsExpanded(JsonExpansionKey, defaultValue: true);
		Categories = [.. JournalCategories.Keys.Select(k => new JournalCategoryViewModel(k, JournalCategories.CategoryIcon(k)))];
		UpdateCategorySelection();
	}

	/// <summary>Rows shown, after the filters, in the chosen order.</summary>
	public BulkObservableCollection<JournalEntryViewModel> Entries { get; } = [];

	public IReadOnlyList<JournalCategoryViewModel> Categories { get; }

	/// <summary>"All events" and every event name seen.</summary>
	public BulkObservableCollection<string> EventTypes { get; } = [JournalFilter.AllEvents];

	public IReadOnlyList<string> TimeRanges => JournalFilter.TimeRanges;

	public IReadOnlyList<string> SortOptions => JournalFilter.Sorts;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSearchText))]
	public partial string? SearchText { get; set; }

	[ObservableProperty]
	public partial string SelectedCategory { get; set; } = JournalCategories.All;

	[ObservableProperty]
	public partial string SelectedEventType { get; set; } = JournalFilter.AllEvents;

	[ObservableProperty]
	public partial string SelectedTimeRange { get; set; } = JournalFilter.AllTime;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsNewestFirst))]
	public partial string SelectedSort { get; set; } = JournalFilter.NewestFirst;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedPosition))]
	public partial JournalEntryViewModel? SelectedEntry { get; set; }

	/// <summary>The JSON block of the details panel is open.</summary>
	[ObservableProperty]
	public partial bool IsJsonExpanded { get; set; } = true;

	[ObservableProperty]
	public partial string CurrentFile { get; private set; } = "—";

	public bool IsNewestFirst => SelectedSort != JournalFilter.OldestFirst;

	public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

	public bool HasEntries => Entries.Count > 0;

	public bool HasSelection => SelectedEntry is not null;

	public int TotalLines => _allEntries.Count;

	public int EventTypeCount => _eventCounts.Count;

	public string LatestEvent => _allEntries.Count > 0 ? _allEntries[^1].EventName : "—";

	/// <summary>"#2 of 236": where the selected line is in the shown list.</summary>
	public string SelectedPosition => SelectedEntry is { } entry && Entries.IndexOf(entry) is >= 0 and var index
		? $"#{index + 1:N0} of {Entries.Count:N0}"
		: string.Empty;

	public string EmptyMessage => _allEntries.Count == 0
		? "No journal lines loaded yet. Load journals or start the game with auto watch on."
		: "No lines match the filters.";

	protected override async Task UpdateFromStateAsync(JournalState state,
		CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var log = state.Log;

		// A full reload creates a new JournalState (and a new log) — start over
		var isReset = !ReferenceEquals(log, _currentLog);
		var batch = log.GetSince(isReset ? 0 : _lastSequence);
		var file = state.FileName;

		if (!isReset && batch.Count == 0)
			return;

		// JSON is read here, off the UI thread
		var rows = batch.Select(entry => new JournalEntryViewModel(entry)).ToArray();

		_currentLog = log;
		if (batch.Count > 0)
			_lastSequence = batch[^1].Sequence;

		await Dispatcher.UIThread.InvokeAsync(() =>
		{
			if (!string.IsNullOrWhiteSpace(file))
				CurrentFile = file;

			Apply(rows, isReset, log.Capacity);
		});
	}

	/// <summary>Adds the new lines (or replaces all of them). UI thread only.</summary>
	internal void Apply(IReadOnlyList<JournalEntryViewModel> rows, bool isReset, int capacity = JournalLog.DefaultCapacity)
	{
		if (isReset)
		{
			_allEntries.Clear();
			_eventCounts.Clear();
		}

		_allEntries.AddRange(rows);
		foreach (var row in rows)
			_eventCounts[row.EventName] = _eventCounts.GetValueOrDefault(row.EventName) + 1;

		var removed = Trim(capacity);

		// Dropping the selected event type's last line selects "All events", which rebuilds
		// the list with these rows already in it: adding them again would show them twice
		var rebuilds = _rebuilds;
		UpdateEventTypes();
		if (_rebuilds == rebuilds)
		{
			// The time range counts back from the newest line, which just moved: a new filter
			var timeWindowMoved = SelectedTimeRange != JournalFilter.AllTime;
			if (isReset || timeWindowMoved || rows.Count > IncrementalLimit || removed.Count > IncrementalLimit)
				Rebuild();
			else
				ApplyIncrementally(rows, removed);
		}

		RaiseCounters();
	}

	/// <summary>
	/// Same filter, a few lines in and out: touches only those lines, never the whole retained log.
	/// </summary>
	private void ApplyIncrementally(IReadOnlyList<JournalEntryViewModel> rows, List<JournalEntryViewModel> removed)
	{
		foreach (var old in removed)
		{
			if (!_filter.IsMatchIgnoringCategory(old))
				continue;

			CountChip(old, -1);
			if (_filter.IsCategoryMatch(old))
				RemoveOldest(old);
		}

		foreach (var row in rows)
		{
			if (!_filter.IsMatchIgnoringCategory(row))
				continue;

			CountChip(row, 1);
			if (!_filter.IsCategoryMatch(row))
				continue;

			if (IsNewestFirst)
				Entries.Insert(0, row);
			else
				Entries.Add(row);
		}

		PublishChipCounts();

		// Only a trimmed line can leave the list here
		if (SelectedEntry is { } selected && removed.Contains(selected))
			SelectedEntry = null;
	}

	// Trimmed lines are the oldest ones, so a shown one sits at the old end of the list:
	// no search through thousands of rows
	private void RemoveOldest(JournalEntryViewModel old)
	{
		var index = IsNewestFirst ? Entries.Count - 1 : 0;
		if (index >= 0 && ReferenceEquals(Entries[index], old))
			Entries.RemoveAt(index);
		else
			Entries.Remove(old);
	}

	/// <summary>The shown lines as the game wrote them, oldest first: the Export button saves this.</summary>
	public string ExportText() => string.Join(Environment.NewLine,
		(IsNewestFirst ? Entries.Reverse() : Entries).Select(e => e.RawLine));

	partial void OnSearchTextChanged(string? value) => _ = ApplySearchDelayedAsync();

	partial void OnSelectedCategoryChanged(string value)
	{
		UpdateCategorySelection();
		Rebuild();
	}

	// Null while the combo box swaps its items
	partial void OnSelectedEventTypeChanged(string value) => Rebuild();

	partial void OnSelectedTimeRangeChanged(string value) => Rebuild();

	partial void OnSelectedSortChanged(string value) => Rebuild();

	partial void OnSelectedEntryChanged(JournalEntryViewModel? value) => OnPropertyChanged(nameof(SelectedPosition));

	[RelayCommand]
	private void ClearSearch() => SearchText = string.Empty;

	[RelayCommand]
	private void SelectCategory(string? category) =>
		SelectedCategory = category is not null && JournalCategories.Keys.Contains(category) ? category : JournalCategories.All;

	[RelayCommand]
	private void SelectPrevious() => Step(-1);

	[RelayCommand]
	private void SelectNext() => Step(1);

	[RelayCommand]
	private void ToggleJson() => IsJsonExpanded = !IsJsonExpanded;

	partial void OnIsJsonExpandedChanged(bool value) => _expansion.SetExpanded(JsonExpansionKey, value, defaultValue: true);

	private void Step(int delta)
	{
		if (Entries.Count == 0)
			return;

		var index = SelectedEntry is null ? -1 : Entries.IndexOf(SelectedEntry);
		SelectedEntry = Entries[Math.Clamp(index + delta, 0, Entries.Count - 1)];
	}

	private List<JournalEntryViewModel> Trim(int capacity)
	{
		var overflow = _allEntries.Count - capacity;
		if (overflow <= 0)
			return [];

		var removed = _allEntries.GetRange(0, overflow);
		_allEntries.RemoveRange(0, overflow);

		foreach (var row in removed)
		{
			if (_eventCounts.TryGetValue(row.EventName, out var count) && count <= 1)
				_eventCounts.Remove(row.EventName);
			else if (count > 1)
				_eventCounts[row.EventName] = count - 1;
		}

		return removed;
	}

	private void Rebuild()
	{
		_rebuilds++;
		_filter = new JournalFilter(SearchText, SelectedCategory, SelectedEventType ?? JournalFilter.AllEvents,
			SelectedTimeRange, NewestTimestamp());

		var shown = _allEntries.Where(_filter.IsMatch);
		var selected = SelectedEntry;

		// One Reset notification instead of thousands of Add notifications
		Entries.ReplaceAll(IsNewestFirst ? shown.Reverse() : shown);
		SelectedEntry = selected is not null && Entries.Contains(selected) ? selected : null;

		UpdateCounts();
		RaiseCounters();
	}

	private DateTime? NewestTimestamp()
	{
		for (var i = _allEntries.Count - 1; i >= 0; i--)
		{
			if (_allEntries[i].Timestamp is { } time)
				return time;
		}

		return null;
	}

	// Chips count what the other filters leave, whatever chip is selected
	private void UpdateCounts()
	{
		_categoryCounts.Clear();
		_matchCount = 0;
		foreach (var entry in _allEntries)
		{
			if (_filter.IsMatchIgnoringCategory(entry))
				CountChip(entry, 1);
		}

		PublishChipCounts();
	}

	private void CountChip(JournalEntryViewModel entry, int delta)
	{
		_matchCount += delta;
		_categoryCounts[entry.Category] = _categoryCounts.GetValueOrDefault(entry.Category) + delta;
	}

	private void PublishChipCounts()
	{
		foreach (var category in Categories)
			category.Count = category.Key == JournalCategories.All
				? _matchCount
				: _categoryCounts.GetValueOrDefault(category.Key);
	}

	private void UpdateEventTypes()
	{
		var names = _eventCounts.Keys.Order(StringComparer.OrdinalIgnoreCase).ToArray();
		if (EventTypes.Count == names.Length + 1 && EventTypes.Skip(1).SequenceEqual(names))
			return;

		var selected = SelectedEventType;
		EventTypes.ReplaceAll([JournalFilter.AllEvents, .. names]);
		SelectedEventType = selected is not null && (selected == JournalFilter.AllEvents || names.Contains(selected))
			? selected
			: JournalFilter.AllEvents;
	}

	private void UpdateCategorySelection()
	{
		foreach (var category in Categories)
			category.IsSelected = category.Key == SelectedCategory;
	}

	private async Task ApplySearchDelayedAsync()
	{
		// Swap first so a keystroke arriving while we await the cancel sees the new source
		var previous = _searchCts;
		var cts = _searchCts = new CancellationTokenSource();

		if (previous is not null)
		{
			await previous.CancelAsync();
			previous.Dispose();
		}

		try
		{
			await Task.Delay(SearchDelay, cts.Token);
		}
		catch (OperationCanceledException)
		{
			return;
		}

		Rebuild();
	}

	private void RaiseCounters()
	{
		OnPropertyChanged(nameof(HasEntries));
		OnPropertyChanged(nameof(EmptyMessage));
		OnPropertyChanged(nameof(TotalLines));
		OnPropertyChanged(nameof(EventTypeCount));
		OnPropertyChanged(nameof(LatestEvent));
		OnPropertyChanged(nameof(SelectedPosition));
	}

	protected override void OnDispose()
	{
		_searchCts?.Cancel();
		_searchCts?.Dispose();

		base.OnDispose();
	}
}
