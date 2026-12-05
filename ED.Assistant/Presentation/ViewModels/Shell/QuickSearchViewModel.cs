using Avalonia.Input;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>A page in the quick search (Ctrl+K) results.</summary>
public sealed partial class QuickSearchEntry : ObservableObject
{
    private readonly QuickSearchViewModel _owner;

    public NavigationItemViewModel Item { get; }

    /// <summary>The page's sidebar group ("Exploration"), shown on the right of the result.</summary>
    public string GroupTitle { get; }

    /// <summary>Words of the title, matched against the query; split once.</summary>
    internal string[] Words { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    internal QuickSearchEntry(QuickSearchViewModel owner, NavigationItemViewModel item, string groupTitle)
    {
        _owner = owner;
        Item = item;
        GroupTitle = groupTitle;
        Words = item.Title.Split([' ', '-', '&'], StringSplitOptions.RemoveEmptyEntries);
    }

    [RelayCommand]
    private void Activate() => _owner.Activate(this);
}

/// <summary>
/// Command palette like Rider / VS Code: Ctrl+K, type part of a page name, Enter. Every page of the sidebar
/// (and Settings) is listed, so nothing is out of reach in the collapsed sidebar either.
/// </summary>
public sealed partial class QuickSearchViewModel : ObservableObject
{
    private readonly QuickSearchEntry[] _entries;
    private int _selectedIndex = -1;

    /// <summary>Matching pages, best first. Rebuilt on every keystroke: a few dozen pages at most.</summary>
    public ObservableCollection<QuickSearchEntry> Results { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasResults { get; private set; }

    public int SelectedIndex => _selectedIndex;

    public QuickSearchEntry? Selected => _selectedIndex >= 0 && _selectedIndex < Results.Count ? Results[_selectedIndex] : null;

    /// <summary>Shown in the search box and the tooltips: ⌘K on macOS.</summary>
    public static string ShortcutText => OperatingSystem.IsMacOS() ? "⌘K" : "Ctrl+K";

    /// <summary>Ctrl+K anywhere in the window (⌘K on macOS; Ctrl+K works there too).</summary>
    public static bool IsShortcut(Key key, KeyModifiers modifiers)
        => key == Key.K && (modifiers is KeyModifiers.Control or KeyModifiers.Meta);

    /// <param name="pages">Every page with its group title (empty for top-level pages), in sidebar order.</param>
    public QuickSearchViewModel(IEnumerable<(NavigationItemViewModel Item, string GroupTitle)> pages)
    {
        _entries = [.. pages.Select(p => new QuickSearchEntry(this, p.Item, p.GroupTitle))];
    }

    partial void OnQueryChanged(string value) => Refresh();

    [RelayCommand]
    public void Open()
    {
        // Opening again (Ctrl+K twice) starts a fresh search
        if (Query.Length == 0)
            Refresh();
        else
            Query = string.Empty;

        IsOpen = true;
    }

    [RelayCommand]
    public void Close() => IsOpen = false;

    /// <summary>The shortcut opens the search, and closes it again.</summary>
    public void Toggle()
    {
        if (IsOpen)
            Close();
        else
            Open();
    }

    /// <summary>Up / Down in the search box; wraps around.</summary>
    public void MoveSelection(int delta)
    {
        if (Results.Count == 0)
            return;

        var index = _selectedIndex < 0 ? 0 : (_selectedIndex + delta) % Results.Count;
        if (index < 0)
            index += Results.Count;

        Select(index);
    }

    /// <summary>Enter: opens the selected page.</summary>
    [RelayCommand]
    public void ActivateSelected()
    {
        if (Selected is { } entry)
            Activate(entry);
    }

    internal void Activate(QuickSearchEntry entry)
    {
        Close();
        if (entry.Item.Command.CanExecute(null))
            entry.Item.Command.Execute(null);
    }

    private void Refresh()
    {
        var query = Query.Trim();
        var matches = new List<(QuickSearchEntry Entry, int Score, int Order)>(_entries.Length);
        for (var i = 0; i < _entries.Length; i++)
        {
            var entry = _entries[i];
            var score = Score(entry, query);
            if (score >= 0)
                matches.Add((entry, score, i));
        }

        // Best first; the sidebar order breaks ties so the list doesn't jump around while typing
        matches.Sort(static (a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order));

        Results.Clear();
        foreach (var match in matches)
        {
            match.Entry.IsSelected = false;
            Results.Add(match.Entry);
        }

        _selectedIndex = -1;
        HasResults = Results.Count > 0;
        if (HasResults)
            Select(0);
    }

    private void Select(int index)
    {
        if (Selected is { } previous)
            previous.IsSelected = false;

        _selectedIndex = index;
        if (Selected is { } current)
            current.IsSelected = true;

        OnPropertyChanged(nameof(SelectedIndex));
        OnPropertyChanged(nameof(Selected));
    }

    /// <summary>
    /// How well a page matches: whole title, title start, a word start, the initials ("sl" → Ship Locker),
    /// anywhere in the title, the group, then the letters in order. -1: no match.
    /// Favorites win ties, so with an empty query they come first.
    /// </summary>
    internal static int Score(QuickSearchEntry entry, string query)
    {
        var favorite = entry.Item.IsFavorite ? 1 : 0;
        if (query.Length == 0)
            return favorite;

        var title = entry.Item.Title;
        int score;
        if (string.Equals(title, query, StringComparison.OrdinalIgnoreCase))
            score = 1000;
        else if (title.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            score = 900;
        else if (AnyWordStartsWith(entry.Words, query))
            score = 800;
        else if (MatchesInitials(entry.Words, query))
            score = 700;
        else if (title.Contains(query, StringComparison.OrdinalIgnoreCase))
            score = 600;
        else if (entry.GroupTitle.Contains(query, StringComparison.OrdinalIgnoreCase))
            score = 400;
        else if (IsSubsequence(title, query))
            score = 200;
        else
            return -1;

        return score + favorite;
    }

    private static bool AnyWordStartsWith(string[] words, string query)
    {
        foreach (var word in words)
        {
            if (word.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool MatchesInitials(string[] words, string query)
    {
        if (words.Length < 2 || query.Length != words.Length)
            return false;

        for (var i = 0; i < words.Length; i++)
        {
            if (char.ToUpperInvariant(words[i][0]) != char.ToUpperInvariant(query[i]))
                return false;
        }

        return true;
    }

    private static bool IsSubsequence(string text, string query)
    {
        var position = 0;
        foreach (var c in text)
        {
            if (position < query.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(query[position]))
                position++;
        }

        return position == query.Length;
    }
}
