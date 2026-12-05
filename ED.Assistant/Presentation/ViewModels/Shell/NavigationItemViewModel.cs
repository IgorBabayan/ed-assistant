using Material.Icons;
using System.Globalization;
using System.Windows.Input;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>A page in the navigation sidebar.</summary>
public partial class NavigationItemViewModel : BaseViewModel
{
    /// <summary>Badges above this show "99+".</summary>
    public const int MaxBadge = 99;

    public string Title { get; }

    /// <summary>
    /// Stable id of the page, kept in the sidebar file (favorites): the title for the app's pages,
    /// "plugin:&lt;title&gt;" for plugin pages.
    /// </summary>
    public string Key { get; }

    /// <summary><see cref="NavigationGroups"/> key of the group the page is listed in; null for top-level pages.</summary>
    public string? GroupKey { get; }

    /// <summary>Icon picture from the design (avares:// path); null for plugin pages.</summary>
    public string? IconPath { get; }

    /// <summary>Plugin pages bring their own Material icon.</summary>
    public MaterialIconKind MaterialIcon { get; }

    public bool HasIconPath => IconPath is not null;

    public ICommand Command { get; }

    public object? TargetInstance { get; }

    /// <summary>The view model this item navigates to; used to compute the active state.</summary>
    public Type TargetViewModel { get; }

    /// <summary>The sidebar that owns the page: favorites are changed through it.</summary>
    internal SidebarViewModel? Owner { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteMenuText))]
    public partial bool IsFavorite { get; set; }

    /// <summary>Something waits on the page (samples in progress, active missions); 0 hides the badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeText))]
    public partial int Badge { get; set; }

    public bool HasBadge => Badge > 0;

    public string BadgeText => Badge > MaxBadge ? $"{MaxBadge}+" : Badge.ToString(CultureInfo.InvariantCulture);

    /// <summary>What the badge counts, for its tooltip.</summary>
    [ObservableProperty]
    public partial string? BadgeToolTip { get; set; }

    public string FavoriteMenuText => IsFavorite ? "Remove from favorites" : "Add to favorites";

    public NavigationItemViewModel(string title, string iconPath, ICommand command, Type targetViewModel,
        string? key = null, string? groupKey = null)
    {
        Title = title;
        IconPath = iconPath;
        Command = command;
        TargetViewModel = targetViewModel;
        Key = key ?? title;
        GroupKey = groupKey;
    }

    public NavigationItemViewModel(string title, MaterialIconKind icon, ICommand command, Type targetViewModel,
        object? targetInstance = null, string? key = null, string? groupKey = null)
    {
        Title = title;
        MaterialIcon = icon;
        Command = command;
        TargetViewModel = targetViewModel;
        TargetInstance = targetInstance;
        Key = key ?? title;
        GroupKey = groupKey;
    }

    /// <summary>Whether the page on screen is this item's page.</summary>
    public bool Matches(object? current) => TargetInstance is not null
        ? ReferenceEquals(TargetInstance, current)
        : current is not null && TargetViewModel.IsInstanceOfType(current);

    [RelayCommand]
    private void ToggleFavorite() => Owner?.ToggleFavorite(this);

    [RelayCommand]
    private void MoveFavoriteUp() => Owner?.MoveFavoriteBy(this, -1);

    [RelayCommand]
    private void MoveFavoriteDown() => Owner?.MoveFavoriteBy(this, 1);
}

/// <summary>Asset paths of the sidebar icons (taken from the design, see Assets/UI).</summary>
public static class NavigationIcons
{
    private const string Root = "avares://ED.Assistant/Assets/UI/Icons/";

    public const string Dashboard = Root + "nav-dashboard.png";
    public const string System = Root + "nav-system.png";
    public const string Materials = Root + "nav-materials.png";
    public const string ShipLocker = Root + "nav-shiplocker.png";
    public const string Exobiology = Root + "nav-exobiology.png";
    public const string Engineering = Root + "nav-engineering.png";
    public const string Evaluator = Root + "nav-evaluator.png";
    public const string Journal = Root + "button-guide.png";
}
