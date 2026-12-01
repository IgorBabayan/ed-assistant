using Avalonia.Threading;
using ED.Assistant.Application.Favorites;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Inventory;
using ED.Assistant.Presentation.ViewModels.Inventory;

namespace ED.Assistant.Presentation.ViewModels.Material;

public partial class MaterialViewModel : LoadableViewModel
{
	internal const string FavoritePrefix = "material:";

	private readonly IFavoritesStore _favorites;

	// The Materials event is only written on login, so most updates can be skipped
	private volatile MaterialsEvent? _lastMaterials;

	private InventoryItemViewModel[] _materials = [];

	public BulkObservableCollection<InventoryItemViewModel> FilteredMaterials { get; } = [];

	/// <summary>Left column: "All Materials", "Raw", "Manufactured", "Encoded" with their amounts.</summary>
	public IReadOnlyList<InventoryCategoryViewModel> CategoryFilters { get; }

	/// <summary>Left column: "Grade 1" … "Grade 5" check boxes.</summary>
	public IReadOnlyList<InventoryFilterOptionViewModel> GradeFilters { get; }

	public IReadOnlyList<string> Categories { get; } =
	[
		InventoryCategories.All,
		InventoryCategories.Raw,
		InventoryCategories.Manufactured,
		InventoryCategories.Encoded
	];

	public IReadOnlyList<string> SortOptions { get; } =
	[
		InventorySort.Name,
		InventorySort.Type,
		InventorySort.Grade,
		InventorySort.Amount,
		InventorySort.Favorites
	];

	[ObservableProperty]
	public partial string SearchText { get; set; } = string.Empty;

	[ObservableProperty]
	public partial string SelectedCategory { get; set; } = InventoryCategories.All;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsSortedByName), nameof(IsSortedByType), nameof(IsSortedByGrade),
		nameof(IsSortedByAmount))]
	public partial string SelectedSort { get; set; } = InventorySort.Name;

	[ObservableProperty]
	public partial InventoryItemViewModel? SelectedMaterial { get; set; }

	// Stat tiles
	[ObservableProperty]
	public partial int TotalCount { get; private set; }

	[ObservableProperty]
	public partial int RawCount { get; private set; }

	[ObservableProperty]
	public partial int ManufacturedCount { get; private set; }

	[ObservableProperty]
	public partial int EncodedCount { get; private set; }

	/// <summary>Sum of the caps of every material held: the "5,127 / 7,500" tile.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CapacityPercent), nameof(CapacityPercentText), nameof(CapacityText))]
	public partial int CapacityTotal { get; private set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CapacityPercent), nameof(CapacityPercentText), nameof(CapacityText))]
	public partial int CapacityUsed { get; private set; }

	[ObservableProperty]
	public partial bool HasNoResults { get; private set; } = true;

	public double CapacityPercent => CapacityTotal <= 0 ? 0 : Math.Clamp(CapacityUsed * 100.0 / CapacityTotal, 0, 100);

	public string CapacityPercentText => $"{Math.Floor(CapacityPercent):0}%";

	public string CapacityText => $"{CapacityUsed:N0} / {CapacityTotal:N0}";

	public bool IsSortedByName => SelectedSort == InventorySort.Name;
	public bool IsSortedByType => SelectedSort == InventorySort.Type;
	public bool IsSortedByGrade => SelectedSort == InventorySort.Grade;
	public bool IsSortedByAmount => SelectedSort == InventorySort.Amount;

	public MaterialViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, IFavoritesStore favorites) : base(journalLoader, stateStore, memoryCache)
	{
		_favorites = favorites;

		CategoryFilters =
		[
			CreateCategory(InventoryCategories.All, "All Materials"),
			CreateCategory(InventoryCategories.Raw, "Raw"),
			CreateCategory(InventoryCategories.Manufactured, "Manufactured"),
			CreateCategory(InventoryCategories.Encoded, "Encoded")
		];

		GradeFilters = Enumerable.Range(MaterialCatalog.MinGrade, MaterialCatalog.MaxGrade)
			.Select(grade => new InventoryFilterOptionViewModel(grade.ToString(), $"Grade {grade}", ApplyFilters))
			.ToArray();

		UpdateCategorySelection();
	}

	protected override async Task UpdateFromStateAsync(JournalState state,
		CancellationToken cancellationToken = default)
	{
		var materialsEvent = state.Materials;
		if (ReferenceEquals(materialsEvent, _lastMaterials))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		// Cached item view models are bound and raise PropertyChanged when updated,
		// so they are created/updated on the UI thread (a few hundred items at most)
		await Dispatcher.UIThread.InvokeAsync(() => Apply(materialsEvent));
	}

	/// <summary>Rebuilds the rows, counters and filters from a Materials event. UI thread only.</summary>
	internal void Apply(MaterialsEvent? materialsEvent)
	{
		var materials = new List<InventoryItemViewModel>();

		AddMaterials(materials, materialsEvent?.Raw, InventoryCategories.Raw);
		AddMaterials(materials, materialsEvent?.Manufactured, InventoryCategories.Manufactured);
		AddMaterials(materials, materialsEvent?.Encoded, InventoryCategories.Encoded);

		_materials = materials.ToArray();

		BuildSummaries();
		ApplyFilters();

		_lastMaterials = materialsEvent;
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

	private void AddMaterials(List<InventoryItemViewModel> target, IEnumerable<MaterialItem>? source,
		string category)
	{
		if (source is null)
			return;

		foreach (var material in source)
		{
			target.Add(GetOrCreateCachedViewModel(
				cacheKey: $"material:{category}:{material.Name}",
				model: material,
				create: x =>
				{
					var vm = new InventoryItemViewModel
					{
						Key = FavoritePrefix + x.Name.ToLowerInvariant(),
						Name = x.FullName,
						Category = category,
						Grade = MaterialCatalog.GetGrade(x.Name),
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
					vm.Grade = MaterialCatalog.GetGrade(x.Name);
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
		// Grades without a check box (unknown materials) are always listed
		var hidden = GradeFilters.Where(x => !x.IsChecked).Select(x => int.Parse(x.Key)).ToHashSet();
		Func<InventoryItemViewModel, bool>? include = hidden.Count == 0 ? null : x => !hidden.Contains(x.Grade);

		var selected = SelectedMaterial;
		FilteredMaterials.ReplaceAll(InventoryQuery.Apply(_materials, SearchText, SelectedCategory, SelectedSort, include));
		SelectedMaterial = selected is not null && FilteredMaterials.Contains(selected) ? selected : null;
		HasNoResults = FilteredMaterials.Count == 0;
	}

	private void BuildSummaries()
	{
		RawCount = InventoryQuery.Total(_materials, InventoryCategories.Raw);
		ManufacturedCount = InventoryQuery.Total(_materials, InventoryCategories.Manufactured);
		EncodedCount = InventoryQuery.Total(_materials, InventoryCategories.Encoded);
		TotalCount = RawCount + ManufacturedCount + EncodedCount;

		CapacityUsed = TotalCount;
		CapacityTotal = _materials.Sum(x => x.MaxCapacity);

		foreach (var category in CategoryFilters)
			category.Count = InventoryQuery.Total(_materials, category.Key);

		foreach (var grade in GradeFilters)
		{
			var value = int.Parse(grade.Key);
			grade.Count = _materials.Where(x => x.Grade == value).Sum(x => x.Count);
		}
	}
}
