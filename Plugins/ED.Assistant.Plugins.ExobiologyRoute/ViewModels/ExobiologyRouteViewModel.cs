using System.Diagnostics;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>
/// Exobiology route page: import a Spansh body search (its link or a CSV export) and list its
/// planets: system, planet, biological signals. They are split in two groups, like the Expedition
/// page: "Not visited" (Spansh's order, open by default) and "Visited" (the last visited first).
/// Any planet can be marked; landing on one marks it. "Exclude collected" (on by default) hides the
/// planets Spansh lists genuses for in both groups. Within a group, a system with two or more planets
/// is one <see cref="BioSystemRow"/> that opens to its planets and marks them all at once; a system with one
/// planet stays a plain row.
/// Rows are built once per import: a mark only moves one row between the groups, the filter only picks
/// among the rows.
/// </summary>
public sealed partial class ExobiologyRouteViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly IBioRouteService _service;
    private readonly IBioRouteFilePicker _picker;
    private BioRoute? _route;
    private IReadOnlyList<BioPlanet>? _shownPlanets;

    // Every planet of the route in Spansh's order: built once per import, reused by every mark and filter
    private BioPlanetRow[] _rows = [];

    // Systems with several planets, per group and per route: reused by every mark and filter, so they stay open or closed
    private readonly Dictionary<string, BioSystemRow> _notVisitedSystems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BioSystemRow> _visitedSystems = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Systems still to visit, in Spansh's order: a <see cref="BioPlanetRow"/> or, for several planets, a <see cref="BioSystemRow"/>.</summary>
    public RowCollection<object> NotVisited { get; } = new();

    /// <summary>Systems already visited, the last visited first: a <see cref="BioPlanetRow"/> or a <see cref="BioSystemRow"/>.</summary>
    public RowCollection<object> Visited { get; } = new();

    /// <summary>Planets in "Not visited".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotVisited), nameof(HasPlanets), nameof(IsFilteredEmpty))]
    public partial int NotVisitedCount { get; private set; }

    /// <summary>Planets in "Visited".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVisited), nameof(HasPlanets), nameof(IsFilteredEmpty))]
    public partial int VisitedCount { get; private set; }

    /// <summary>Systems in "Not visited".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotVisitedSummary))]
    public partial int NotVisitedSystemCount { get; private set; }

    /// <summary>Systems in "Visited".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisitedSummary))]
    public partial int VisitedSystemCount { get; private set; }

    public bool HasNotVisited => NotVisitedCount > 0;
    public bool HasVisited => VisitedCount > 0;

    /// <summary>"67 systems", shown on the group's header: a group lists systems.</summary>
    public string NotVisitedSummary => BioTexts.Systems(NotVisitedSystemCount);
    public string VisitedSummary => BioTexts.Systems(VisitedSystemCount);

    /// <summary>"Not visited" is open by default, "Visited" closed.</summary>
    [ObservableProperty]
    public partial bool IsNotVisitedExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsVisitedExpanded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilteredEmpty))]
    public partial bool HasRoute { get; private set; }

    /// <summary>The filter lets at least one planet through: the groups are shown.</summary>
    public bool HasPlanets => NotVisitedCount + VisitedCount > 0;

    /// <summary>Every planet of the route is sampled already, and they are hidden.</summary>
    public bool IsFilteredEmpty => HasRoute && !HasPlanets;

    /// <summary>On by default: planets someone has sampled are not shown.</summary>
    [ObservableProperty]
    public partial bool ExcludeCollected { get; set; } = true;

    /// <summary>A CSV without genuses can't tell sampled planets: the toggle does nothing then.</summary>
    public bool CanExcludeCollected => _route?.KnowsCollected ?? false;

    public bool HasNoCollectedInfo => _route is { KnowsCollected: false };

    /// <summary>"312 of 845 planets · 533 sampled hidden", or "845 planets in 790 systems".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>The route's name, under the summary.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportLinkCommand))]
    public partial string LinkText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportLinkCommand), nameof(ImportFileCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>What the last import did; empty when there's nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    public bool HasMessage => Message.Length > 0;

    public ExobiologyRouteViewModel(IBioRouteService service, IBioRouteFilePicker picker,
        IPluginSettings<ExobiologyRouteViewState> viewState)
    {
        _service = service;
        RestoreViewState(viewState);
        _picker = picker;
        _service.Changed += OnRouteChanged;
        Show(_service.Current);
    }

    /// <summary>Runs a change of bound properties on the UI thread; tests run it inline.</summary>
    internal Action<Action> OnUIThread { get; set; } = Post;

    // The route follows the service's own events, not the journal snapshot
    public Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct) => Task.CompletedTask;

    public void Dispose() => _service.Changed -= OnRouteChanged;

    private void OnRouteChanged(object? sender, EventArgs e)
    {
        var current = _service.Current;
        OnUIThread(() => Show(current));
    }

    /// <summary>Shows <paramref name="route"/>. UI thread only.</summary>
    internal void Show(BioRoute? route)
    {
        if (route is not null && ReferenceEquals(route, _route))
            return;

        var knewCollected = CanExcludeCollected;
        var hadRoute = _route is not null;
        _route = route;
        Title = route?.Name ?? string.Empty;
        HasRoute = route is not null;
        if (knewCollected != CanExcludeCollected || hadRoute != HasRoute)
        {
            OnPropertyChanged(nameof(CanExcludeCollected));
            OnPropertyChanged(nameof(HasNoCollectedInfo));
        }

        if (route is null)
        {
            _shownPlanets = null;
            _rows = [];
            ForgetSystems();
            Regroup(reset: true);
            return;
        }

        // Marking keeps the planets: only the marks change and a row moves between the groups
        var newRoute = !ReferenceEquals(route.Planets, _shownPlanets);
        if (newRoute)
        {
            _shownPlanets = route.Planets;
            var rows = new BioPlanetRow[route.Planets.Count];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = new BioPlanetRow(route.Planets[i]);
            _rows = rows;
            ForgetSystems();
        }

        foreach (var row in _rows)
            row.IsVisited = route.IsVisited(row.Body);

        Regroup(reset: newRoute);
    }

    partial void OnExcludeCollectedChanged(bool value) => Regroup(reset: true);

    private void ForgetSystems()
    {
        _notVisitedSystems.Clear();
        _visitedSystems.Clear();
    }

    /// <summary>
    /// Splits the rows the filter lets through into the two groups: "Not visited" in Spansh's order,
    /// "Visited" last visited first, each grouped by system. A mark changes one row: the groups follow it
    /// with one change each; a new route or filter replaces them whole.
    /// </summary>
    private void Regroup(bool reset)
    {
        BioPlanetRow[] open = [], done = [];
        var excluding = ExcludeCollected && CanExcludeCollected;
        if (_route is { } route && _rows.Length > 0)
        {
            var visited = route.Visited;
            var openList = new List<BioPlanetRow>(Math.Max(0, _rows.Length - visited.Count));
            var doneList = new List<BioPlanetRow>(visited.Count);
            foreach (var row in _rows)
            {
                if (excluding && row.IsCollected)
                    continue;
                (row.IsVisited ? doneList : openList).Add(row);
            }

            var rank = new Dictionary<string, int>(visited.Count, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < visited.Count; i++)
                rank[visited[i]] = i;

            open = openList.ToArray();
            done = doneList.OrderByDescending(r => rank.GetValueOrDefault(r.Body, -1)).ToArray();
        }

        var openItems = GroupBySystem(open, _notVisitedSystems, visited: false, reset);
        var doneItems = GroupBySystem(done, _visitedSystems, visited: true, reset);
        if (reset)
        {
            NotVisited.ResetTo(openItems);
            Visited.ResetTo(doneItems);
        }
        else
        {
            NotVisited.SyncTo(openItems);
            Visited.SyncTo(doneItems);
        }

        NotVisitedCount = open.Length;
        VisitedCount = done.Length;
        NotVisitedSystemCount = openItems.Length;
        VisitedSystemCount = doneItems.Length;
        Summary = _route is not { } shown ? string.Empty
            : excluding ? $"{BioTexts.Count(open.Length + done.Length)} of {BioTexts.Planets(shown.Planets.Count)} · {BioTexts.Count(shown.CollectedCount)} sampled hidden"
            : $"{BioTexts.Planets(shown.Planets.Count)} in {BioTexts.Systems(shown.SystemCount)}";
    }

    /// <summary>
    /// One item per system, where its first planet stands in <paramref name="rows"/>: the planet itself when it is the
    /// system's only one, otherwise the system's <see cref="BioSystemRow"/> (reused from <paramref name="systems"/>)
    /// with its planets in the same order. One pass, no sorting.
    /// </summary>
    private static object[] GroupBySystem(BioPlanetRow[] rows, Dictionary<string, BioSystemRow> systems, bool visited, bool reset)
    {
        if (rows.Length == 0)
            return [];

        // Index of each system's item, and the planets of the systems seen more than once
        var slots = new Dictionary<string, int>(rows.Length, StringComparer.OrdinalIgnoreCase);
        var items = new List<object>(rows.Length);
        Dictionary<int, List<BioPlanetRow>>? several = null;
        foreach (var row in rows)
        {
            if (!slots.TryGetValue(row.System, out var slot))
            {
                slots.Add(row.System, items.Count);
                items.Add(row);
                continue;
            }

            several ??= [];
            if (!several.TryGetValue(slot, out var planets))
                several.Add(slot, planets = [(BioPlanetRow)items[slot]]);
            planets.Add(row);
        }

        if (several is not null)
        {
            foreach (var (slot, planets) in several)
            {
                var name = planets[0].System;
                if (!systems.TryGetValue(name, out var system))
                    systems.Add(name, system = new BioSystemRow(name, visited));
                system.SetPlanets(planets, reset);
                items[slot] = system;
            }
        }

        return items.ToArray();
    }

    [RelayCommand]
    private void ToggleNotVisitedGroup() => IsNotVisitedExpanded = !IsNotVisitedExpanded;

    [RelayCommand]
    private void ToggleVisitedGroup() => IsVisitedExpanded = !IsVisitedExpanded;

    private IPluginSettings<ExobiologyRouteViewState>? _viewState;
    private Task _savingViewState = Task.CompletedTask;

    /// <summary>The pending saves of the groups' state; completes when the last one is written.</summary>
    internal Task SavingViewState => _savingViewState;

    /// <summary>Opens the groups as the commander left them. Constructor only: before the saves are wired.</summary>
    private void RestoreViewState(IPluginSettings<ExobiologyRouteViewState> viewState)
    {
        var state = viewState.Current;
        IsNotVisitedExpanded = state.IsNotVisitedExpanded;
        IsVisitedExpanded = state.IsVisitedExpanded;
        _viewState = viewState;
    }

    partial void OnIsNotVisitedExpandedChanged(bool value) => SaveViewState();

    partial void OnIsVisitedExpandedChanged(bool value) => SaveViewState();

    /// <summary>Saves the groups' state in the background, one save after another, so a click never waits for the disk.</summary>
    private void SaveViewState()
    {
        if (_viewState is not { } settings)
            return;

        var state = new ExobiologyRouteViewState { IsNotVisitedExpanded = IsNotVisitedExpanded, IsVisitedExpanded = IsVisitedExpanded };
        if (state == settings.Current)
            return;

        _savingViewState = _savingViewState.ContinueWith(async _ =>
        {
            try
            {
                await settings.SaveAsync(state);
            }
            catch (Exception ex)
            {
                // Only the groups' state is lost: the page keeps working
                Trace.WriteLine($"Exobiology route: cannot save the groups' state: {ex.Message}");
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    /// <summary>Moves a planet to the other group: to "Visited" (at its head), or back to "Not visited" (in Spansh's order).</summary>
    [RelayCommand]
    private void ToggleVisited(BioPlanetRow? row)
    {
        if (row is not null)
            _service.SetVisited(row.Body, !row.IsVisited);
    }

    /// <summary>
    /// Moves every planet under a system's header to the other group at once: one change of the route, one save and
    /// one regrouping, however many planets the system has.
    /// </summary>
    [RelayCommand]
    private void ToggleSystemVisited(BioSystemRow? system)
    {
        if (system is null || system.Planets.Count == 0)
            return;

        // "Visited" lists the last visited first: marking from the last planet keeps the system's order there
        var planets = system.Planets;
        var bodies = new string[planets.Count];
        for (var i = 0; i < bodies.Length; i++)
            bodies[i] = planets[bodies.Length - 1 - i].Body;

        _service.SetVisited(bodies, !system.IsVisited);
    }

    private bool CanImportLink() => !IsBusy && !string.IsNullOrWhiteSpace(LinkText);

    [RelayCommand(CanExecute = nameof(CanImportLink))]
    private async Task ImportLink(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        Say("Fetching the search from Spansh…", false);
        try
        {
            var result = await _service.ImportLinkAsync(LinkText, cancellationToken);
            if (result.IsSuccess)
                LinkText = string.Empty;
            Say(result.Message, !result.IsSuccess);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanImportFile() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanImportFile))]
    private async Task ImportFile(Visual? owner)
    {
        var path = await _picker.PickCsvAsync(owner);
        if (path is null)
            return;

        IsBusy = true;
        try
        {
            var result = await _service.ImportFileAsync(path);
            Say(result.Message, !result.IsSuccess);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Clear()
    {
        _service.Clear();
        Say(string.Empty, false);
    }

    private void Say(string message, bool isError)
    {
        Message = message;
        IsError = isError;
    }

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
