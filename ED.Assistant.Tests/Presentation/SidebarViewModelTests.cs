using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Presentation.ViewModels.Shell;
using Material.Icons;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Navigation sidebar: groups, collapsed rail, favorites, accordion mode and activity badges.</summary>
public sealed class SidebarViewModelTests
{
    private sealed class MemorySidebarStore(SidebarState? state = null) : ISidebarStateStore
    {
        // No favorites unless a test asks for them: the defaults have tests of their own
        public SidebarState State { get; private set; } = state ?? new SidebarState(Favorites: []);
        public int Saves { get; private set; }

        public SidebarState Load() => State;

        public void Save(SidebarState state)
        {
            State = state;
            Saves++;
        }
    }

    // Stand-ins for the pages' view models: the active state is computed from the type
    private sealed class DashboardPage;
    private sealed class SystemPage;
    private sealed class ExobiologyPage;
    private sealed class ShipPage;
    private sealed class MissionsPage;
    private sealed class JournalPage;

    private static NavigationItemViewModel Page(string title, Type target, string? group = null)
        => new(title, MaterialIconKind.Circle, new RelayCommand(() => { }), target, groupKey: group);

    private static List<NavigationItemViewModel> Pages() =>
    [
        Page("Dashboard", typeof(DashboardPage)),
        Page("System", typeof(SystemPage), NavigationGroups.Exploration),
        Page("Exobiology", typeof(ExobiologyPage), NavigationGroups.Exploration),
        Page("Ship", typeof(ShipPage), NavigationGroups.ShipAndEquipment),
        Page("Missions", typeof(MissionsPage), NavigationGroups.Activities),
        Page("Journal", typeof(JournalPage), NavigationGroups.Utilities)
    ];

    private static SidebarViewModel Create(MemorySidebarStore store, IEnumerable<NavigationItemViewModel>? pages = null)
        => new(pages ?? Pages(), Page("Settings", typeof(object)), store);

    private static NavigationItemViewModel Item(SidebarViewModel sidebar, string title)
        => sidebar.Items.Single(i => i.Title == title);

    private static NavigationGroupViewModel Group(SidebarViewModel sidebar, string key)
        => sidebar.Groups.Single(g => g.Key == key);

    [Fact]
    public void Pages_AreGroupedInTheDesignOrder()
    {
        var sidebar = Create(new MemorySidebarStore());

        Assert.Equal(new string[] { "Dashboard" }, sidebar.TopItems.Select(i => i.Title));
        Assert.Equal(new string[] { NavigationGroups.Exploration, NavigationGroups.ShipAndEquipment, NavigationGroups.Activities, NavigationGroups.Utilities },
            sidebar.Groups.Select(g => g.Key));
        Assert.Equal(new string[] { "EXPLORATION", "SHIP & EQUIPMENT", "ACTIVITIES", "UTILITIES" }, sidebar.Groups.Select(g => g.Title));
        Assert.Equal(new string[] { "System", "Exobiology" }, Group(sidebar, NavigationGroups.Exploration).Items.Select(i => i.Title));
        Assert.Equal(new string[] { "Dashboard", "System", "Exobiology", "Ship", "Missions", "Journal" }, sidebar.Items.Select(i => i.Title));
    }

    [Fact]
    public void EmptyGroups_AreNotShown_AndUnknownGroupsGoToPlugins()
    {
        var sidebar = Create(new MemorySidebarStore(),
        [
            Page("Dashboard", typeof(DashboardPage)),
            Page("Odd", typeof(object), "no-such-group")
        ]);

        var group = Assert.Single(sidebar.Groups);
        Assert.Equal(NavigationGroups.Plugins, group.Key);
        Assert.Equal("Odd", Assert.Single(group.Items).Title);
    }

    [Theory]
    [InlineData("Explorer", null, NavigationGroups.Exploration)]
    [InlineData("Discoveries", null, NavigationGroups.Exploration)]
    [InlineData("Expedition", null, NavigationGroups.Exploration)]
    [InlineData("Carrier Cargo", null, NavigationGroups.ShipAndEquipment)]
    [InlineData("Something New", null, NavigationGroups.Plugins)]
    [InlineData("Something New", "bogus", NavigationGroups.Plugins)]
    [InlineData("Something New", NavigationGroups.Activities, NavigationGroups.Activities)]
    [InlineData("Explorer", NavigationGroups.Utilities, NavigationGroups.Utilities)]
    public void PluginPages_GoToTheGroupTheyAskFor_ElseAKnownOne(string title, string? requested, string expected)
        => Assert.Equal(expected, NavigationGroups.ForPluginPage(title, requested));

    [Fact]
    public void ActivePage_IsMarked_ButDoesNotOpenItsGroup()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);
        var exploration = Group(sidebar, NavigationGroups.Exploration);
        Assert.False(exploration.IsExpanded);

        sidebar.UpdateActive(new ExobiologyPage());

        Assert.True(Item(sidebar, "Exobiology").IsActive);
        Assert.False(Item(sidebar, "System").IsActive);
        Assert.True(exploration.IsActive);
        Assert.False(exploration.IsExpanded);
        Assert.False(Group(sidebar, NavigationGroups.Activities).IsActive);
        Assert.All(sidebar.Groups, g => Assert.False(g.IsExpanded));
        Assert.Equal(0, store.Saves);

        sidebar.UpdateActive(new DashboardPage());

        Assert.True(Item(sidebar, "Dashboard").IsActive);
        Assert.False(Item(sidebar, "Exobiology").IsActive);
        Assert.False(exploration.IsActive);
        Assert.False(exploration.IsExpanded);
    }

    [Fact]
    public void OpeningAFavorite_LeavesItsGroupClosed()
    {
        var store = new MemorySidebarStore(new SidebarState(Favorites: ["Exobiology", "Missions"]));
        var sidebar = Create(store);
        Assert.Equal(new string[] { "Exobiology", "Missions" }, sidebar.Favorites.Select(i => i.Title));

        sidebar.UpdateActive(new ExobiologyPage());
        sidebar.UpdateActive(new MissionsPage());

        Assert.True(Item(sidebar, "Missions").IsActive);
        Assert.True(Group(sidebar, NavigationGroups.Activities).IsActive);
        Assert.All(sidebar.Groups, g => Assert.False(g.IsExpanded));
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void Navigating_KeepsGroupsAsTheCommanderLeftThem()
    {
        var sidebar = Create(new MemorySidebarStore());
        var exploration = Group(sidebar, NavigationGroups.Exploration);
        var ship = Group(sidebar, NavigationGroups.ShipAndEquipment);

        // Opened by hand: stays open while browsing elsewhere
        ship.ToggleCommand.Execute(null);
        sidebar.UpdateActive(new SystemPage());
        Assert.True(ship.IsExpanded);
        Assert.False(exploration.IsExpanded);

        // Closed by hand: stays closed, even coming back to it from another group
        exploration.ToggleCommand.Execute(null);
        exploration.ToggleCommand.Execute(null);
        sidebar.UpdateActive(new ShipPage());
        sidebar.UpdateActive(new ExobiologyPage());
        Assert.False(exploration.IsExpanded);
        Assert.True(ship.IsExpanded);
    }

    [Fact]
    public void ExpandedGroups_AreRememberedBetweenRuns()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);

        Group(sidebar, NavigationGroups.Activities).ToggleCommand.Execute(null);
        Group(sidebar, NavigationGroups.Utilities).ToggleCommand.Execute(null);

        var restored = Create(new MemorySidebarStore(store.State));
        Assert.Equal(new bool[] { false, false, true, true }, restored.Groups.Select(g => g.IsExpanded));
    }

    [Fact]
    public void NothingIsSaved_WhileTheSidebarIsBuilt()
    {
        var store = new MemorySidebarStore(new SidebarState(IsCollapsed: true, IsAccordionMode: true,
            ExpandedGroups: [NavigationGroups.Exploration, NavigationGroups.Utilities], Favorites: ["Ship"]));

        var sidebar = Create(store);

        Assert.Equal(0, store.Saves);
        Assert.True(sidebar.IsCollapsed);
        Assert.True(sidebar.IsAccordionMode);
        // A saved state is shown as it was, even two groups open in accordion mode
        Assert.True(Group(sidebar, NavigationGroups.Exploration).IsExpanded);
        Assert.True(Group(sidebar, NavigationGroups.Utilities).IsExpanded);
    }

    [Fact]
    public void AccordionMode_KeepsOneGroupOpen()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);
        sidebar.ExpandAllCommand.Execute(null);
        Assert.All(sidebar.Groups, g => Assert.True(g.IsExpanded));

        sidebar.UpdateActive(new MissionsPage());
        sidebar.IsAccordionMode = true;

        // Only the group of the page on screen stays open
        Assert.Equal(new bool[] { false, false, true, false }, sidebar.Groups.Select(g => g.IsExpanded));
        Assert.True(store.State.IsAccordionMode);
        Assert.Equal(new string[] { NavigationGroups.Activities }, store.State.ExpandedGroups);
        Assert.False(sidebar.ExpandAllCommand.CanExecute(null));

        Group(sidebar, NavigationGroups.Utilities).ToggleCommand.Execute(null);
        Assert.Equal(new bool[] { false, false, false, true }, sidebar.Groups.Select(g => g.IsExpanded));

        // Navigating leaves the groups alone
        sidebar.UpdateActive(new SystemPage());
        Assert.Equal(new bool[] { false, false, false, true }, sidebar.Groups.Select(g => g.IsExpanded));

        sidebar.ToggleAccordionModeCommand.Execute(null);
        Assert.False(sidebar.IsAccordionMode);
        Assert.True(sidebar.ExpandAllCommand.CanExecute(null));
    }

    [Fact]
    public void CollapseAll_ClosesEveryGroup()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);
        sidebar.ExpandAllCommand.Execute(null);

        sidebar.CollapseAllCommand.Execute(null);

        Assert.All(sidebar.Groups, g => Assert.False(g.IsExpanded));
        Assert.Empty(store.State.ExpandedGroups!);
    }

    [Fact]
    public void Collapsing_SwitchesToTheIconRail_AndIsRemembered()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);
        Assert.Equal(SidebarViewModel.ExpandedWidth, sidebar.Width);
        Assert.True(sidebar.IsFull);

        sidebar.ToggleCollapsedCommand.Execute(null);

        Assert.True(sidebar.IsCollapsed);
        Assert.False(sidebar.IsFull);
        Assert.Equal(SidebarViewModel.CollapsedWidth, sidebar.Width);
        Assert.Equal("Expand sidebar", sidebar.ToggleToolTip);
        Assert.True(store.State.IsCollapsed);
        Assert.True(Create(new MemorySidebarStore(store.State)).IsCollapsed);
    }

    [Fact]
    public void Widths_FollowTheDesign()
    {
        Assert.InRange(SidebarViewModel.ExpandedWidth, 224, 240);
        Assert.Equal(64, SidebarViewModel.CollapsedWidth);
    }

    [Fact]
    public void Favorites_ArePinnedInOrder_AndRemembered()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);
        Assert.False(sidebar.HasFavorites);

        Item(sidebar, "Exobiology").ToggleFavoriteCommand.Execute(null);
        Item(sidebar, "System").ToggleFavoriteCommand.Execute(null);
        sidebar.ToggleFavorite(Item(sidebar, "Missions"));

        Assert.True(sidebar.HasFavorites);
        Assert.Equal(new string[] { "Exobiology", "System", "Missions" }, sidebar.Favorites.Select(i => i.Title));
        Assert.True(Item(sidebar, "System").IsFavorite);
        Assert.Equal("Remove from favorites", Item(sidebar, "System").FavoriteMenuText);
        Assert.Equal(new string[] { "Exobiology", "System", "Missions" }, store.State.Favorites);

        Item(sidebar, "System").ToggleFavoriteCommand.Execute(null);

        Assert.False(Item(sidebar, "System").IsFavorite);
        Assert.Equal("Add to favorites", Item(sidebar, "System").FavoriteMenuText);
        Assert.Equal(new string[] { "Exobiology", "Missions" }, store.State.Favorites);

        var restored = Create(new MemorySidebarStore(store.State));
        Assert.Equal(new string[] { "Exobiology", "Missions" }, restored.Favorites.Select(i => i.Title));
        Assert.True(Item(restored, "Missions").IsFavorite);
    }

    private static List<NavigationItemViewModel> PagesWith(params NavigationItemViewModel[] extra) => [.. Pages(), .. extra];

    private static NavigationItemViewModel Explorer()
        => new("Explorer", MaterialIconKind.Telescope, new RelayCommand(() => { }), typeof(object), new object(),
            key: "plugin:Explorer", groupKey: NavigationGroups.Exploration);

    [Fact]
    public void DefaultFavorites_AreExobiologyEvaluatorAndExplorer()
    {
        var store = new MemorySidebarStore(new SidebarState());
        var sidebar = Create(store, PagesWith(Page("Evaluator", typeof(object), NavigationGroups.Utilities), Explorer()));

        Assert.Equal(new string[] { "Exobiology", "Evaluator", "Explorer" }, sidebar.Favorites.Select(i => i.Title));
        Assert.All(sidebar.Favorites, i => Assert.True(i.IsFavorite));
        Assert.True(sidebar.HasFavorites);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void DefaultFavorites_SkipExplorer_WhileItsPluginIsOff()
    {
        var sidebar = Create(new MemorySidebarStore(new SidebarState()),
            PagesWith(Page("Evaluator", typeof(object), NavigationGroups.Utilities)));

        Assert.Equal(new string[] { "Exobiology", "Evaluator" }, sidebar.Favorites.Select(i => i.Title));
    }

    [Fact]
    public void DefaultFavorites_GiveWayToTheCommandersOwn()
    {
        var store = new MemorySidebarStore(new SidebarState());
        var sidebar = Create(store, PagesWith(Page("Evaluator", typeof(object), NavigationGroups.Utilities), Explorer()));

        // Unpinning everything is remembered: the defaults don't come back
        foreach (var item in sidebar.Favorites.ToArray())
            sidebar.ToggleFavorite(item);

        Assert.Empty(store.State.Favorites!);
        var restored = Create(new MemorySidebarStore(store.State),
            PagesWith(Page("Evaluator", typeof(object), NavigationGroups.Utilities), Explorer()));
        Assert.Empty(restored.Favorites);
    }

    [Fact]
    public void DefaultFavorites_AreTheDocumentedOnes()
        => Assert.Equal(new string[] { "Exobiology", "Evaluator", "plugin:Explorer" }, SidebarViewModel.DefaultFavorites);

    [Fact]
    public void Favorites_OfMissingPages_AreKept()
    {
        // A plugin turned off: its page comes back pinned when it is turned on again
        var store = new MemorySidebarStore(new SidebarState(Favorites: ["plugin:Explorer", "Ship"]));
        var sidebar = Create(store);
        Assert.Equal(new string[] { "Ship" }, sidebar.Favorites.Select(i => i.Title));

        sidebar.ToggleFavorite(Item(sidebar, "Journal"));

        Assert.Equal(new string[] { "Ship", "Journal", "plugin:Explorer" }, store.State.Favorites);
    }

    [Fact]
    public void Settings_CannotBePinned()
    {
        var store = new MemorySidebarStore();
        var sidebar = Create(store);

        sidebar.SettingsItem.ToggleFavoriteCommand.Execute(null);
        sidebar.ToggleFavorite(sidebar.SettingsItem);

        Assert.Empty(sidebar.Favorites);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public void DraggingFavorites_ReordersThem_AndSavesOnTheDrop()
    {
        var store = new MemorySidebarStore(new SidebarState(Favorites: ["Dashboard", "System", "Ship"]));
        var sidebar = Create(store);

        // While dragging: moved on screen, nothing written
        Assert.True(sidebar.MoveFavorite(0, 1));
        Assert.True(sidebar.MoveFavorite(1, 2));
        Assert.Equal(new string[] { "System", "Ship", "Dashboard" }, sidebar.Favorites.Select(i => i.Title));
        Assert.Equal(0, store.Saves);

        sidebar.CommitFavoriteOrder();

        Assert.Equal(1, store.Saves);
        Assert.Equal(new string[] { "System", "Ship", "Dashboard" }, store.State.Favorites);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 3)]
    [InlineData(3, 0)]
    [InlineData(1, 1)]
    public void MoveFavorite_OutOfRangeOrInPlace_DoesNothing(int from, int to)
    {
        var sidebar = Create(new MemorySidebarStore(new SidebarState(Favorites: ["Dashboard", "System", "Ship"])));

        Assert.False(sidebar.MoveFavorite(from, to));
        Assert.Equal(new string[] { "Dashboard", "System", "Ship" }, sidebar.Favorites.Select(i => i.Title));
    }

    [Fact]
    public void FavoriteMenu_MovesUpAndDown()
    {
        var store = new MemorySidebarStore(new SidebarState(Favorites: ["Dashboard", "System", "Ship"]));
        var sidebar = Create(store);

        Item(sidebar, "Ship").MoveFavoriteUpCommand.Execute(null);
        Assert.Equal(new string[] { "Dashboard", "Ship", "System" }, store.State.Favorites);

        Item(sidebar, "Dashboard").MoveFavoriteDownCommand.Execute(null);
        Assert.Equal(new string[] { "Ship", "Dashboard", "System" }, store.State.Favorites);

        // Past the ends: nothing moves, nothing is written
        var saves = store.Saves;
        Item(sidebar, "Ship").MoveFavoriteUpCommand.Execute(null);
        Item(sidebar, "System").MoveFavoriteDownCommand.Execute(null);
        Assert.Equal(saves, store.Saves);
    }

    [Fact]
    public void Activity_ShowsBadges_AndDotsOnClosedGroups()
    {
        var sidebar = Create(new MemorySidebarStore(new SidebarState(Favorites: ["Missions"])));
        var exobiology = Item(sidebar, "Exobiology");
        var missions = Item(sidebar, "Missions");
        var exploration = Group(sidebar, NavigationGroups.Exploration);

        sidebar.ApplyActivity(new NavigationActivity(SamplesInProgress: 2, ActiveMissions: 1));

        Assert.True(exobiology.HasBadge);
        Assert.Equal("2", exobiology.BadgeText);
        Assert.Equal("2 species being sampled", exobiology.BadgeToolTip);
        Assert.Equal("1 active mission", missions.BadgeToolTip);
        Assert.True(exploration.HasActivity);
        Assert.True(exploration.ShowCollapsedActivity);
        Assert.True(Group(sidebar, NavigationGroups.Activities).HasActivity);
        Assert.False(Group(sidebar, NavigationGroups.Utilities).HasActivity);
        Assert.True(sidebar.FavoritesGroup.HasActivity);

        // An open group shows the badge itself, not the dot
        exploration.ToggleCommand.Execute(null);
        Assert.False(exploration.ShowCollapsedActivity);

        sidebar.ApplyActivity(NavigationActivity.None);

        Assert.False(exobiology.HasBadge);
        Assert.Null(exobiology.BadgeToolTip);
        Assert.False(exploration.HasActivity);
        Assert.False(sidebar.FavoritesGroup.HasActivity);
    }

    [Fact]
    public void RailFlyoutPage_Navigates()
    {
        var opened = 0;
        var page = new NavigationItemViewModel("System", MaterialIconKind.Circle, new RelayCommand(() => opened++), typeof(SystemPage));
        var blocked = new NavigationItemViewModel("Ship", MaterialIconKind.Circle, new RelayCommand(() => opened++, () => false), typeof(ShipPage));

        Assert.True(ED.Assistant.Presentation.Views.Shell.SidebarView.Navigate(page));
        Assert.False(ED.Assistant.Presentation.Views.Shell.SidebarView.Navigate(blocked));
        Assert.False(ED.Assistant.Presentation.Views.Shell.SidebarView.Navigate(null));
        Assert.Equal(1, opened);
    }

    [Fact]
    public void QuickSearch_ListsEveryPageAndSettings()
    {
        var sidebar = Create(new MemorySidebarStore());

        sidebar.QuickSearch.Open();

        Assert.Equal(new string[] { "Dashboard", "System", "Exobiology", "Ship", "Missions", "Journal", "Settings" },
            sidebar.QuickSearch.Results.Select(r => r.Item.Title));
        Assert.Equal("Exploration", sidebar.QuickSearch.Results.Single(r => r.Item.Title == "System").GroupTitle);
        Assert.Equal("Ship & Equipment", sidebar.QuickSearch.Results.Single(r => r.Item.Title == "Ship").GroupTitle);
        Assert.Equal(string.Empty, sidebar.QuickSearch.Results.Single(r => r.Item.Title == "Settings").GroupTitle);
    }
}
