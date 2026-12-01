using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Inventory;

/// <summary>An entry of the left filter column: "Raw 1,842". Selecting it picks the type.</summary>
public sealed partial class InventoryCategoryViewModel : ObservableObject
{
	/// <summary>Category key, also the value of the Type combo box ("All", "Raw", ...).</summary>
	public string Key { get; init; } = string.Empty;

	public string Title { get; init; } = string.Empty;

	public MaterialIconKind IconKind { get; init; }

	[ObservableProperty]
	public partial int Count { get; set; }

	[ObservableProperty]
	public partial bool IsSelected { get; set; }
}

/// <summary>A check box of the left filter column: "Grade 4 687", "Low stock (&lt; 25%) 148".</summary>
public sealed partial class InventoryFilterOptionViewModel : ObservableObject
{
	private readonly Action? _changed;

	public InventoryFilterOptionViewModel(string key, string title, Action? changed = null)
	{
		Key = key;
		Title = title;
		_changed = changed;
	}

	public string Key { get; }

	public string Title { get; }

	[ObservableProperty]
	public partial int Count { get; set; }

	[ObservableProperty]
	public partial bool IsChecked { get; set; } = true;

	partial void OnIsCheckedChanged(bool value) => _changed?.Invoke();
}
