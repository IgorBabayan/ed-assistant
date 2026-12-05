using ED.Assistant.Plugins;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>
/// A collapsible category of the sidebar ("EXPLORATION", ...). In the collapsed sidebar it is a single
/// icon whose flyout lists its pages.
/// </summary>
public sealed partial class NavigationGroupViewModel : ObservableObject
{
    public string Key { get; }

    /// <summary>Shown uppercase, like the design's category labels.</summary>
    public string Title { get; }

    public MaterialIconKind Icon { get; }

    public ObservableCollection<NavigationItemViewModel> Items { get; }

    internal SidebarViewModel? Owner { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCollapsedActivity))]
    public partial bool IsExpanded { get; set; }

    /// <summary>The page on screen is in this group: its rail icon is highlighted.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>One of its pages has a badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCollapsedActivity))]
    public partial bool HasActivity { get; set; }

    /// <summary>A closed group still shows that something inside waits.</summary>
    public bool ShowCollapsedActivity => HasActivity && !IsExpanded;

    public NavigationGroupViewModel(string key, string title, MaterialIconKind icon,
        IEnumerable<NavigationItemViewModel>? items = null)
    {
        Key = key;
        Title = title;
        Icon = icon;
        Items = new ObservableCollection<NavigationItemViewModel>(items ?? []);
    }

    [RelayCommand]
    private void Toggle() => Owner?.SetGroupExpanded(this, !IsExpanded);

    internal void RefreshActivity()
    {
        var any = false;
        foreach (var item in Items)
        {
            if (item.HasBadge)
            {
                any = true;
                break;
            }
        }

        HasActivity = any;
    }
}

/// <summary>The sidebar categories, in their order, and the group of every page.</summary>
public static class NavigationGroups
{
    public const string Exploration = PluginPageGroups.Exploration;
    public const string ShipAndEquipment = PluginPageGroups.ShipAndEquipment;
    public const string Activities = PluginPageGroups.Activities;
    public const string Utilities = PluginPageGroups.Utilities;
    public const string Plugins = PluginPageGroups.Plugins;

    /// <summary>Key, title and icon of each group, in sidebar order.</summary>
    public static IReadOnlyList<(string Key, string Title, MaterialIconKind Icon)> All { get; } =
    [
        (Exploration, "EXPLORATION", MaterialIconKind.Telescope),
        (ShipAndEquipment, "SHIP & EQUIPMENT", MaterialIconKind.Rocket),
        (Activities, "ACTIVITIES", MaterialIconKind.SwordCross),
        (Utilities, "UTILITIES", MaterialIconKind.Layers),
        (Plugins, "PLUGINS", MaterialIconKind.PuzzleOutline)
    ];

    // Bundled plugins built before PluginPage.Group existed: they keep working on older hosts that way
    private static readonly Dictionary<string, string> KnownPluginPages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Explorer"] = Exploration,
        ["Discoveries"] = Exploration,
        ["Expedition"] = Exploration,
        ["Carrier Cargo"] = ShipAndEquipment
    };

    public static bool IsKnown(string? key)
    {
        foreach (var group in All)
        {
            if (string.Equals(group.Key, key, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>The group a plugin asked for, else the known one for its title, else "Plugins".</summary>
    public static string ForPluginPage(string title, string? requestedGroup)
    {
        if (IsKnown(requestedGroup))
            return requestedGroup!;

        return KnownPluginPages.TryGetValue(title, out var known) ? known : Plugins;
    }
}
