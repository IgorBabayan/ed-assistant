using ED.Assistant.Presentation.Helpers.Inventory;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Inventory;

public enum StockLevel
{
	Low,
	Medium,
	High
}

/// <summary>
/// One row of the Materials or Ship Locker table. Instances are cached and reused between
/// journal reloads, so every value that can change is observable.
/// </summary>
public sealed partial class InventoryItemViewModel : ObservableObject
{
	/// <summary>Stock below this share of the cap is "low".</summary>
	public const double LowStockPercent = 25;

	/// <summary>Stock above this share of the cap is "high".</summary>
	public const double HighStockPercent = 75;

	/// <summary>Page-specific key used for favourites, e.g. "material:antimony".</summary>
	public string Key { get; init; } = string.Empty;

	[ObservableProperty]
	public partial string Name { get; set; } = string.Empty;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(MaxCapacity), nameof(StockText), nameof(Percent), nameof(PercentText),
		nameof(StockLevel), nameof(TypeText), nameof(IconKind), nameof(Description))]
	public partial string Category { get; set; } = string.Empty;

	/// <summary>1…5 for engineering materials, 0 when the item has no grade.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(MaxCapacity), nameof(StockText), nameof(Percent), nameof(PercentText),
		nameof(StockLevel), nameof(GradeText), nameof(HasGrade), nameof(Description))]
	public partial int Grade { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(StockText), nameof(Percent), nameof(PercentText), nameof(StockLevel))]
	public partial int Count { get; set; }

	[ObservableProperty]
	public partial bool IsFavorite { get; set; }

	/// <summary>Raised when the star is toggled, to save it.</summary>
	public event Action<InventoryItemViewModel>? FavoriteChanged;

	public int MaxCapacity => MaterialCatalog.GetCapacity(Category, Grade);

	public string StockText => $"{Count:N0} / {MaxCapacity:N0}";

	/// <summary>0…100 share of the cap.</summary>
	public double Percent => MaxCapacity <= 0 ? 0 : Math.Clamp(Count * 100.0 / MaxCapacity, 0, 100);

	public string PercentText => Count <= 0 ? "0%"
		: Percent < 1 ? "< 1%"
		: $"{Math.Floor(Percent):0}%";

	public StockLevel StockLevel => Percent < LowStockPercent ? StockLevel.Low
		: Percent > HighStockPercent ? StockLevel.High
		: StockLevel.Medium;

	public bool HasGrade => Grade > 0;

	/// <summary>"G4"; also the pill's Tag that picks its colour.</summary>
	public string GradeText => HasGrade ? $"G{Grade}" : "—";

	/// <summary>Singular type for the pill: "Raw", "Component", "Data".</summary>
	public string TypeText => Category switch
	{
		InventoryCategories.Items => "Item",
		InventoryCategories.Components => "Component",
		InventoryCategories.Consumables => "Consumable",
		_ => Category
	};

	public string Description => Category switch
	{
		InventoryCategories.Items => "Goods for engineers and missions",
		InventoryCategories.Components => "Component for suit and weapon upgrades",
		InventoryCategories.Consumables => "Field consumable for on-foot missions",
		InventoryCategories.Data => "Downloaded data for suit and weapon upgrades",
		_ => MaterialCatalog.Describe(Category, Grade)
	};

	public MaterialIconKind IconKind => InventoryCategories.GetIcon(Category);

	partial void OnIsFavoriteChanged(bool value) => FavoriteChanged?.Invoke(this);
}
