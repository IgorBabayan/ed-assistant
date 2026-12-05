using System.Collections.Specialized;
using System.Globalization;
using ED.Assistant.Application.Navigation;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>
/// The navigation sidebar: favorites, top-level pages and collapsible groups, expanded (224–240 px) or
/// collapsed to an icon rail (64 px) whose icons open the group's pages in a flyout. Its mode, open groups
/// and favorites are kept in sidebar.json. Everything runs on the UI thread.
/// </summary>
public sealed partial class SidebarViewModel : BaseViewModel
{
    public const double ExpandedWidth = 232;
    public const double CollapsedWidth = 64;

    /// <summary>Pages that show activity badges (keys of <see cref="NavigationItemViewModel.Key"/>).</summary>
    internal const string ExobiologyKey = "Exobiology";
    internal const string MissionsKey = "Missions";

    /// <summary>The Explorer plugin's page (<see cref="NavigationItemViewModel.Key"/> of plugin pages).</summary>
    internal const string ExplorerKey = "plugin:Explorer";

    /// <summary>
    /// Pinned until the commander changes the favorites for the first time. Pages that aren't there are
    /// skipped (Explorer while its plugin is off), and come in once they are, as long as nothing was saved.
    /// </summary>
    public static IReadOnlyList<string> DefaultFavorites { get; } = [ExobiologyKey, "Evaluator", ExplorerKey];

    private readonly ISidebarStateStore _store;
    private readonly Dictionary<string, NavigationItemViewModel> _itemsByKey = new(StringComparer.Ordinal);
    private readonly bool _ready;
    private SidebarState _state;
    private NavigationGroupViewModel? _activeGroup;
    private NavigationActivity _activity;

    /// <summary>Every page, in sidebar order (top-level pages first, then each group's).</summary>
    public IReadOnlyList<NavigationItemViewModel> Items { get; }

    /// <summary>Pages outside any group (Dashboard).</summary>
    public IReadOnlyList<NavigationItemViewModel> TopItems { get; }

    /// <summary>The categories that have pages, in <see cref="NavigationGroups.All"/> order.</summary>
    public IReadOnlyList<NavigationGroupViewModel> Groups { get; }

    /// <summary>The pinned pages as a group: the rail's star icon opens them in a flyout.</summary>
    public NavigationGroupViewModel FavoritesGroup { get; }

    /// <summary>Pinned pages, in the commander's order (drag and drop).</summary>
    public ObservableCollection<NavigationItemViewModel> Favorites => FavoritesGroup.Items;

    /// <summary>Settings: fixed at the bottom of the sidebar, also found by the quick search.</summary>
    public NavigationItemViewModel SettingsItem { get; }

    public QuickSearchViewModel QuickSearch { get; }

    [ObservableProperty]
    public partial bool HasFavorites { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Width), nameof(IsFull), nameof(ToggleToolTip))]
    public partial bool IsCollapsed { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExpandAllCommand))]
    public partial bool IsAccordionMode { get; set; }

    /// <summary>The full sidebar (not the icon rail).</summary>
    public bool IsFull => !IsCollapsed;

    public double Width => IsCollapsed ? CollapsedWidth : ExpandedWidth;

    public string ToggleToolTip => IsCollapsed ? "Expand sidebar" : "Collapse sidebar";

    public SidebarViewModel(IEnumerable<NavigationItemViewModel> pages, NavigationItemViewModel settings,
        ISidebarStateStore store)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(store);

        _store = store;
        _state = store.Load();
        SettingsItem = settings;

        var all = pages.ToArray();
        foreach (var item in all)
        {
            item.Owner = this;
            _itemsByKey.TryAdd(item.Key, item);
        }

        TopItems = [.. all.Where(i => i.GroupKey is null)];

        var expanded = _state.ExpandedGroups is { } keys ? new HashSet<string>(keys, StringComparer.Ordinal) : null;
        var groups = new List<NavigationGroupViewModel>();
        foreach (var (key, title, icon) in NavigationGroups.All)
        {
            var members = all.Where(i => i.GroupKey is not null && GroupOf(i) == key).ToArray();
            if (members.Length == 0)
                continue;

            groups.Add(new NavigationGroupViewModel(key, title, icon, members)
            {
                Owner = this,
                IsExpanded = expanded?.Contains(key) == true
            });
        }

        Groups = groups;
        Items = [.. TopItems, .. groups.SelectMany(g => g.Items)];

        FavoritesGroup = new NavigationGroupViewModel("favorites", "FAVORITES", MaterialIconKind.Star) { Owner = this };
        foreach (var key in _state.Favorites ?? DefaultFavorites)
        {
            if (_itemsByKey.TryGetValue(key, out var item) && !item.IsFavorite)
            {
                item.IsFavorite = true;
                Favorites.Add(item);
            }
        }

        HasFavorites = Favorites.Count > 0;
        Favorites.CollectionChanged += OnFavoritesChanged;

        IsCollapsed = _state.IsCollapsed;
        IsAccordionMode = _state.IsAccordionMode;

        QuickSearch = new QuickSearchViewModel(
            Items.Select(i => (i, GroupTitleOf(i)))
                .Append((settings, string.Empty)));

        _ready = true;
    }

    [RelayCommand]
    private void ToggleCollapsed() => IsCollapsed = !IsCollapsed;

    [RelayCommand]
    private void ToggleAccordionMode() => IsAccordionMode = !IsAccordionMode;

    [RelayCommand(CanExecute = nameof(CanExpandAll))]
    private void ExpandAll()
    {
        foreach (var group in Groups)
            group.IsExpanded = true;

        SaveExpandedGroups();
    }

    private bool CanExpandAll() => !IsAccordionMode;

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var group in Groups)
            group.IsExpanded = false;

        SaveExpandedGroups();
    }

    partial void OnIsCollapsedChanged(bool value) => Save(_state with { IsCollapsed = value });

    partial void OnIsAccordionModeChanged(bool value)
    {
        if (value && _ready)
        {
            // Only one group stays open: the one of the page on screen, else the first open one
            var keep = _activeGroup is { IsExpanded: true } ? _activeGroup : Groups.FirstOrDefault(g => g.IsExpanded);
            foreach (var group in Groups)
                group.IsExpanded = ReferenceEquals(group, keep);

            _state = _state with { ExpandedGroups = ExpandedKeys() };
        }

        Save(_state with { IsAccordionMode = value });
    }

    /// <summary>Opens or closes a group; in accordion mode opening it closes the others.</summary>
    public void SetGroupExpanded(NavigationGroupViewModel group, bool expanded)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (ReferenceEquals(group, FavoritesGroup) || group.IsExpanded == expanded)
            return;

        group.IsExpanded = expanded;
        if (expanded && IsAccordionMode)
        {
            foreach (var other in Groups)
            {
                if (!ReferenceEquals(other, group))
                    other.IsExpanded = false;
            }
        }

        SaveExpandedGroups();
    }

    /// <summary>Pins the page at the end of the favorites, or unpins it.</summary>
    public void ToggleFavorite(NavigationItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_itemsByKey.ContainsKey(item.Key))
            return;

        item.IsFavorite = !item.IsFavorite;
        if (item.IsFavorite)
            Favorites.Add(item);
        else
            Favorites.Remove(item);

        SaveFavorites();
    }

    /// <summary>
    /// Moves a favorite while it is dragged; not saved until <see cref="CommitFavoriteOrder"/> (the drop).
    /// </summary>
    /// <returns>Whether the order changed.</returns>
    public bool MoveFavorite(int from, int to)
    {
        if (from < 0 || from >= Favorites.Count || to < 0 || to >= Favorites.Count || from == to)
            return false;

        Favorites.Move(from, to);
        return true;
    }

    /// <summary>The drop: keeps the order the favorites were dragged into.</summary>
    public void CommitFavoriteOrder() => SaveFavorites();

    /// <summary>Move up / down from the favorite's menu (the keyboard alternative to dragging).</summary>
    public void MoveFavoriteBy(NavigationItemViewModel item, int delta)
    {
        var from = Favorites.IndexOf(item);
        if (from >= 0 && MoveFavorite(from, from + delta))
            SaveFavorites();
    }

    /// <summary>
    /// Marks the page on screen; its group opens when the commander arrives in it from another group
    /// (a group closed by hand stays closed while browsing inside it).
    /// </summary>
    public void UpdateActive(object? current)
    {
        NavigationGroupViewModel? activeGroup = null;
        foreach (var group in Groups)
        {
            var active = false;
            foreach (var item in group.Items)
            {
                item.IsActive = item.Matches(current);
                active |= item.IsActive;
            }

            group.IsActive = active;
            if (active)
                activeGroup = group;
        }

        foreach (var item in TopItems)
            item.IsActive = item.Matches(current);

        if (activeGroup is not null && !ReferenceEquals(activeGroup, _activeGroup))
            SetGroupExpanded(activeGroup, true);

        _activeGroup = activeGroup;
    }

    /// <summary>Badges: samples in progress on Exobiology, active missions on Missions.</summary>
    public void ApplyActivity(NavigationActivity activity)
    {
        if (activity == _activity)
            return;

        _activity = activity;
        SetBadge(ExobiologyKey, activity.SamplesInProgress,
            activity.SamplesInProgress == 1 ? "1 species being sampled" : $"{activity.SamplesInProgress} species being sampled");
        SetBadge(MissionsKey, activity.ActiveMissions,
            activity.ActiveMissions == 1 ? "1 active mission" : $"{activity.ActiveMissions} active missions");

        foreach (var group in Groups)
            group.RefreshActivity();

        FavoritesGroup.RefreshActivity();
    }

    protected override void OnDispose()
    {
        Favorites.CollectionChanged -= OnFavoritesChanged;
        base.OnDispose();
    }

    private void SetBadge(string key, int count, string toolTip)
    {
        if (!_itemsByKey.TryGetValue(key, out var item))
            return;

        item.Badge = count;
        item.BadgeToolTip = count > 0 ? toolTip : null;
    }

    private void OnFavoritesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        HasFavorites = Favorites.Count > 0;
        FavoritesGroup.RefreshActivity();
    }

    private static string GroupOf(NavigationItemViewModel item)
        => NavigationGroups.IsKnown(item.GroupKey) ? item.GroupKey! : NavigationGroups.Plugins;

    private static string GroupTitleOf(NavigationItemViewModel item)
    {
        if (item.GroupKey is null)
            return string.Empty;

        var key = GroupOf(item);
        foreach (var group in NavigationGroups.All)
        {
            if (group.Key == key)
                return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(group.Title.ToLowerInvariant());
        }

        return string.Empty;
    }

    private string[] ExpandedKeys() => [.. Groups.Where(g => g.IsExpanded).Select(g => g.Key)];

    private void SaveExpandedGroups() => Save(_state with { ExpandedGroups = ExpandedKeys() });

    private void SaveFavorites()
    {
        // Favorites of pages that are not here now (a plugin turned off) are kept for when they come back
        var missing = (_state.Favorites ?? []).Where(key => !_itemsByKey.ContainsKey(key));
        Save(_state with { Favorites = [.. Favorites.Select(i => i.Key), .. missing] });
    }

    private void Save(SidebarState state)
    {
        if (!_ready || state == _state)
            return;

        _state = state;
        _store.Save(state);
    }
}
