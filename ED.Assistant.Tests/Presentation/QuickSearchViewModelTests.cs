using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Presentation.ViewModels.Shell;
using Material.Icons;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Quick search (Ctrl+K): finding a page by part of its name and opening it from the keyboard.</summary>
public sealed class QuickSearchViewModelTests
{
    private readonly List<string> _opened = [];

    private NavigationItemViewModel Page(string title)
        => new(title, MaterialIconKind.Circle, new RelayCommand(() => _opened.Add(title)), typeof(object));

    private QuickSearchViewModel Create(params string[] titles)
        => new(titles.Select(t => (Page(t), t == "System" || t == "Exobiology" ? "Exploration" : "Ship & Equipment")));

    private static string[] Titles(QuickSearchViewModel search) => [.. search.Results.Select(r => r.Item.Title)];

    [Fact]
    public void Open_ListsEveryPage_AndSelectsTheFirst()
    {
        var search = Create("Dashboard", "System", "Ship Locker");

        Assert.False(search.IsOpen);
        search.OpenCommand.Execute(null);

        Assert.True(search.IsOpen);
        Assert.Equal(new[] { "Dashboard", "System", "Ship Locker" }, Titles(search));
        Assert.True(search.HasResults);
        Assert.Equal(0, search.SelectedIndex);
        Assert.True(search.Results[0].IsSelected);
    }

    [Fact]
    public void Query_RanksTitleStartsBeforeWordsBeforeAnywhere()
    {
        var search = Create("Materials", "Mining", "Ship Locker", "Combat", "Missions", "Exobiology");
        search.Open();

        search.Query = "mi";

        // Title starts first (sidebar order between equals), then a letter-by-letter match
        Assert.Equal(new[] { "Mining", "Missions" }, Titles(search).Take(2));

        search.Query = "lock";
        Assert.Equal(new[] { "Ship Locker" }, Titles(search));

        search.Query = "bio";
        Assert.Equal(new[] { "Exobiology" }, Titles(search));
    }

    [Fact]
    public void Query_MatchesInitials_AndTheGroup()
    {
        var search = Create("Ship Locker", "Ship", "System");
        search.Open();

        search.Query = "sl";
        Assert.Equal("Ship Locker", Titles(search)[0]);

        // "explor" is only in the group name of System
        search.Query = "explor";
        Assert.Equal(new[] { "System" }, Titles(search));
    }

    [Fact]
    public void Query_WithoutMatch_ShowsNothing()
    {
        var search = Create("Dashboard", "System");
        search.Open();

        search.Query = "zzz";

        Assert.Empty(search.Results);
        Assert.False(search.HasResults);
        Assert.Null(search.Selected);
    }

    [Fact]
    public void Favorites_ComeFirst_WithAnEmptyQuery()
    {
        var search = Create("Dashboard", "System", "Combat");
        search.Open();
        search.Results.Single(r => r.Item.Title == "Combat").Item.IsFavorite = true;

        // Reopening refreshes the order
        search.Close();
        search.Open();

        Assert.Equal(new[] { "Combat", "Dashboard", "System" }, Titles(search));
    }

    [Fact]
    public void UpAndDown_MoveTheSelection_AndWrapAround()
    {
        var search = Create("Dashboard", "System", "Combat");
        search.Open();

        search.MoveSelection(1);
        Assert.Equal("System", search.Selected!.Item.Title);
        Assert.False(search.Results[0].IsSelected);
        Assert.True(search.Results[1].IsSelected);

        search.MoveSelection(1);
        search.MoveSelection(1);
        Assert.Equal("Dashboard", search.Selected!.Item.Title);

        search.MoveSelection(-1);
        Assert.Equal("Combat", search.Selected!.Item.Title);
        Assert.Single(search.Results, r => r.IsSelected);
    }

    [Fact]
    public void Enter_OpensTheSelectedPage_AndCloses()
    {
        var search = Create("Dashboard", "System", "Combat");
        search.Open();
        search.Query = "com";

        search.ActivateSelectedCommand.Execute(null);

        Assert.Equal(new[] { "Combat" }, _opened);
        Assert.False(search.IsOpen);
    }

    [Fact]
    public void Click_OpensThatPage()
    {
        var search = Create("Dashboard", "System");
        search.Open();

        search.Results[1].ActivateCommand.Execute(null);

        Assert.Equal(new[] { "System" }, _opened);
        Assert.False(search.IsOpen);
    }

    [Fact]
    public void Reopening_StartsAFreshSearch()
    {
        var search = Create("Dashboard", "System");
        search.Open();
        search.Query = "sys";
        search.Close();

        search.Toggle();

        Assert.True(search.IsOpen);
        Assert.Equal(string.Empty, search.Query);
        Assert.Equal(2, search.Results.Count);

        search.Toggle();
        Assert.False(search.IsOpen);
    }

    [Theory]
    [InlineData(Key.K, KeyModifiers.Control, true)]
    [InlineData(Key.K, KeyModifiers.Meta, false)]
    [InlineData(Key.K, KeyModifiers.None, false)]
    [InlineData(Key.K, KeyModifiers.Control | KeyModifiers.Shift, false)]
    [InlineData(Key.P, KeyModifiers.Control, false)]
    public void Shortcut_IsCtrlK(Key key, KeyModifiers modifiers, bool expected)
        => Assert.Equal(expected, QuickSearchViewModel.IsShortcut(key, modifiers));
}
