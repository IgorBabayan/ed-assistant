using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.Explorer.Valuation;
using Material.Icons;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

/// <summary>A body group of the filter column: "Icy Bodies 12".</summary>
public sealed partial class ExplorerCategoryViewModel(string key, MaterialIconKind icon) : ObservableObject
{
    public string Key { get; } = key;
    public MaterialIconKind Icon { get; } = icon;

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A scan type check box of the filter column: "FSS + FD 17".</summary>
public sealed partial class ExplorerScanFilterViewModel(ScanKind kind, Action changed) : ObservableObject
{
    public ScanKind Kind { get; } = kind;
    public string Title { get; } = ExplorerItemViewModel.ScanText(kind);
    public string Tip { get; } = BodyValueCatalog.Describe(kind);

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>A numbered button of the pager.</summary>
public sealed record ExplorerPageButton(int Number, bool IsCurrent);
