using Avalonia.Threading;
using ED.Assistant.Application.Favorites;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Inventory;
using ED.Assistant.Presentation.ViewModels.Inventory;

namespace ED.Assistant.Presentation.ViewModels.ShipLocker;

public partial class ShipLockerViewModel : LoadableViewModel
{
	internal const string FavoritePrefix = "ship-locker:";

	private readonly IFavoritesStore _favorites;

	// Replaced only when a new ShipLocker line arrives; skip rebuilds for every other line
	private volatile ShipLockerEvent? _lastShipLocker;

	private InventoryItemViewModel[] _items = [];

	public BulkObservableCollection<InventoryItemViewModel> FilteredItems { get; } = [];

	/// <summary>Left column: "All Items", "Components", "Consumables", "Data", "Items".</summary>
	public IReadOnlyList<InventoryCategoryViewModel> CategoryFilters { get; }

	/// <summary>Left column: low / medium / high stock check boxes.</summary>
	public IReadOnlyList<InventoryFilterOptionViewModel> StockFilters { get; }

	public IReadOnlyList<string> Categories { get; } =
	[
		InventoryCategories.All,
		InventoryCategories.Components,
		InventoryCategories.Consumables,
		InventoryCategories.Data,
		InventoryCategories.Items
	];

	public IReadOnlyList<string> SortOptions { get; } =
	[
		InventorySort.Name,
		InventorySort.Type,
		InventorySort.Amount,
		InventorySort.Favorites
	];

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial string SelectedCategory { get; set; } = InventoryCategories.All;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsSortedByName), nameof(IsSortedByType), nameof(IsSortedByAmount))]
	public partial string SelectedSort { get; set; } = InventorySort.Name;

	[ObservableProperty]
	public partial InventoryItemViewModel? SelectedItem { get; set; }

	// Stat tiles
	[ObservableProperty]
	public partial int TotalCount { get; private set; }

	[ObservableProperty]
	public partial int ComponentsCount { get; private set; }

	[ObservableProperty]
	public partial int ConsumablesCount { get; private set; }

	[ObservableProperty]
	public partial int DataCount { get; private set; }

	[ObservableProperty]
	public partial int ItemsCount { get; private set; }

	/// <summary>Number of different items below a quarter of their cap.</summary>
	[ObservableProperty]
	public partial int LowStockCount { get; private set; }

	[ObservableProperty]
	public partial bool HasNoResults { get; private set; } = true;

	public bool IsSortedByName => SelectedSort == InventorySort.Name;
	public bool IsSortedByType => SelectedSort == InventorySort.Type;
	public bool IsSortedByAmount => SelectedSort == InventorySort.Amount;

	public ShipLockerViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IFavoritesStore favorites) : base(journalLoader, stateStore, memoryCache)
	{
		_favorites = favorites;

		CategoryFilters =
		[
			CreateCategory(InventoryCategories.All, "All Items"),
			CreateCategory(InventoryCategories.Components, "Components"),
			CreateCategory(InventoryCategories.Consumables, "Consumables"),
			CreateCategory(InventoryCategories.Data, "Data"),
			CreateCategory(InventoryCategories.Items, "Goods")
		];

		StockFilters =
		[
			new InventoryFilterOptionViewModel(nameof(StockLevel.Low), "Low stock (< 25%)", ApplyFilters),
			new InventoryFilterOptionViewModel(nameof(StockLevel.Medium), "Medium (25 – 75%)", ApplyFilters),
			new InventoryFilterOptionViewModel(nameof(StockLevel.High), "High (> 75%)", ApplyFilters)
		];

		UpdateCategorySelection();
	}

	protected override async Task UpdateFromStateAsync(JournalState state,
		CancellationToken cancellationToken = default)
	{
		var shipLocker = state.ShipLocker;
		if (ReferenceEquals(shipLocker, _lastShipLocker))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		// Cached item view models are bound and raise PropertyChanged when updated,
		// so they are created/updated on the UI thread
		await Dispatcher.UIThread.InvokeAsync(() => Apply(shipLocker));
	}

	/// <summary>Rebuilds the rows, counters and filters from a ShipLocker event. UI thread only.</summary>
	internal void Apply(ShipLockerEvent? shipLocker)
	{
		var items = new List<InventoryItemViewModel>();

		AddItems(items, shipLocker?.Items, InventoryCategories.Items);
		AddItems(items, shipLocker?.Components, InventoryCategories.Components);
		AddItems(items, shipLocker?.Consumables, InventoryCategories.Consumables);
		AddItems(items, shipLocker?.Data, InventoryCategories.Data);

		_items = items.ToArray();

		BuildSummaries();
		ApplyFilters();

		_lastShipLocker = shipLocker;
	}

	partial void OnSearchTextChanged(string value) => ApplyFilters();

	partial void OnSelectedCategoryChanged(string value)
	{
		UpdateCategorySelection();
		ApplyFilters();
	}

	partial void OnSelectedSortChanged(string value) => ApplyFilters();

	[RelayCommand]
	private void SelectCategory(string? category) =>
		SelectedCategory = category is not null && Categories.Contains(category) ? category : InventoryCategories.All;

	[RelayCommand]
	private void SortBy(string? sort)
	{
		if (sort is not null && SortOptions.Contains(sort))
			SelectedSort = sort;
	}

	[RelayCommand]
	private void ShowLowStock()
	{
		foreach (var filter in StockFilters)
			filter.IsChecked = filter.Key == nameof(StockLevel.Low);
	}

	private InventoryCategoryViewModel CreateCategory(string key, string title) => new()
	{
		Key = key,
		Title = title,
		IconKind = InventoryCategories.GetIcon(key)
	};

	private void UpdateCategorySelection()
	{
		foreach (var category in CategoryFilters)
			category.IsSelected = category.Key == SelectedCategory;
	}

	private void AddItems(List<InventoryItemViewModel> target, IEnumerable<MaterialItem>? source, string category)
	{
		if (source is null)
			return;

		// The same item is listed once per owner / mission: one row with the total amount
		foreach (var group in source.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
		{
			var first = group.First();
			var stock = (Name: first.Name, FullName: first.FullName, Count: group.Sum(x => (int)x.Count));

			target.Add(GetOrCreateCachedViewModel(
				cacheKey: $"ship-locker:{category}:{stock.Name.ToLowerInvariant()}",
				model: stock,
				create: x =>
				{
					var vm = new InventoryItemViewModel
					{
						Key = FavoritePrefix + x.Name.ToLowerInvariant(),
						Name = x.FullName,
						Category = category,
						Count = x.Count
					};
					vm.IsFavorite = _favorites.Contains(vm.Key);
					vm.FavoriteChanged += OnFavoriteChanged;
					return vm;
				},
				update: (vm, x) =>
				{
					vm.Name = x.FullName;
					vm.Category = category;
					vm.Count = x.Count;
				}));
		}
	}

	private void OnFavoriteChanged(InventoryItemViewModel item)
	{
		_favorites.Set(item.Key, item.IsFavorite);

		if (SelectedSort == InventorySort.Favorites)
			ApplyFilters();
	}

	private void ApplyFilters()
	{
		var shown = StockFilters.Where(x => x.IsChecked).Select(x => Enum.Parse<StockLevel>(x.Key)).ToHashSet();
		Func<InventoryItemViewModel, bool>? include = shown.Count == StockFilters.Count
			? null
			: x => shown.Contains(x.StockLevel);

		var selected = SelectedItem;
		FilteredItems.ReplaceAll(InventoryQuery.Apply(_items, SearchText, SelectedCategory, SelectedSort, include));
		SelectedItem = selected is not null && FilteredItems.Contains(selected) ? selected : null;
		HasNoResults = FilteredItems.Count == 0;
	}

	private void BuildSummaries()
	{
		ComponentsCount = InventoryQuery.Total(_items, InventoryCategories.Components);
		ConsumablesCount = InventoryQuery.Total(_items, InventoryCategories.Consumables);
		DataCount = InventoryQuery.Total(_items, InventoryCategories.Data);
		ItemsCount = InventoryQuery.Total(_items, InventoryCategories.Items);
		TotalCount = ComponentsCount + ConsumablesCount + DataCount + ItemsCount;
		LowStockCount = _items.Count(x => x.StockLevel == StockLevel.Low);

		foreach (var category in CategoryFilters)
			category.Count = InventoryQuery.Total(_items, category.Key);

		foreach (var filter in StockFilters)
		{
			var level = Enum.Parse<StockLevel>(filter.Key);
			filter.Count = _items.Count(x => x.StockLevel == level);
		}
	}
}
