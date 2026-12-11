using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;
using ED.Assistant.Plugins.GalaxyPlotter.Services;

namespace ED.Assistant.Plugins.GalaxyPlotter.ViewModels;

/// <summary>
/// Galaxy plotter page: import a Spansh Galaxy Plotter route from its results link and follow it;
/// systems are ticked off as the journal arrives in them. Each system shows Spansh's REFUEL and
/// NEUTRON marks, refuel stops in yellow. The systems are split in two groups, like the Expedition
/// page: "Not visited" (the next system first, open by default) and "Visited" (the last visited
/// first). Only the head of a group can be moved by hand. Rows are built once per import: a tick
/// only re-marks them and moves one row between the groups.
/// </summary>
public sealed partial class GalaxyPlotterViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly IGalaxyPlotterService _service;
    private GalaxyRoute? _route;
    private IReadOnlyList<GalaxyJump>? _shownJumps;

    // Every system of the route in route order: built once per import, reused by every tick
    private GalaxyJumpRow[] _rows = [];

    /// <summary>Systems still to visit, the next one first (in route order).</summary>
    public RowCollection<GalaxyJumpRow> NotVisited { get; } = new();

    /// <summary>Systems already visited, the last visited first.</summary>
    public RowCollection<GalaxyJumpRow> Visited { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotVisited), nameof(NotVisitedSummary))]
    public partial int NotVisitedCount { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVisited), nameof(VisitedSummary))]
    public partial int VisitedCount { get; private set; }

    public bool HasNotVisited => NotVisitedCount > 0;
    public bool HasVisited => VisitedCount > 0;

    /// <summary>"67 systems", shown on the group's header.</summary>
    public string NotVisitedSummary => Systems(NotVisitedCount);
    public string VisitedSummary => Systems(VisitedCount);

    /// <summary>"Not visited" starts open (the next systems are what the page is for), "Visited" collapsed.</summary>
    [ObservableProperty]
    public partial bool IsNotVisitedExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsVisitedExpanded { get; set; }

    [ObservableProperty]
    public partial bool HasRoute { get; private set; }

    /// <summary>"Sol → Colonia".</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>"12 / 124 systems".</summary>
    [ObservableProperty]
    public partial string Progress { get; private set; } = string.Empty;

    /// <summary>"124 systems · 3 refuel stops · 98 neutron stars".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsComplete { get; private set; }

    /// <summary>The next system, ready to paste into the galaxy map; empty when the route is done.</summary>
    [ObservableProperty]
    public partial string NextSystem { get; private set; } = string.Empty;

    /// <summary>"Refuel here · Neutron star", or "Route complete".</summary>
    [ObservableProperty]
    public partial string NextDetail { get; private set; } = string.Empty;

    /// <summary>The next system is a refuel stop: its panel is yellow too.</summary>
    [ObservableProperty]
    public partial bool IsNextRefuel { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportLinkCommand))]
    public partial string LinkText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportLinkCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>What the last import did; empty when there's nothing to say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    public bool HasMessage => Message.Length > 0;

    public GalaxyPlotterViewModel(IGalaxyPlotterService service, IPluginSettings<GalaxyPlotterViewState> viewState)
    {
        _service = service;
        RestoreViewState(viewState);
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
    internal void Show(GalaxyRoute? route)
    {
        if (route is not null && ReferenceEquals(route, _route))
            return;

        _route = route;
        HasRoute = route is not null;
        ShowHeader(route);

        if (route is null)
        {
            _shownJumps = null;
            _rows = [];
            Regroup(reset: true);
            return;
        }

        // Ticking keeps the jumps: only the marks change and a row moves between the groups
        var newRoute = !ReferenceEquals(route.Jumps, _shownJumps);
        if (newRoute)
        {
            _shownJumps = route.Jumps;
            var rows = new GalaxyJumpRow[route.Jumps.Count];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = new GalaxyJumpRow(route.Jumps[i]);
            _rows = rows;
        }

        // "Next" is the next system along the route
        var next = route.NextIndex;
        for (var i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            row.IsVisited = route.IsVisited(row.System);
            row.IsNext = i == next;
        }

        Regroup(reset: newRoute);
    }

    private void ShowHeader(GalaxyRoute? route)
    {
        Title = route?.Name ?? string.Empty;
        if (route is null)
        {
            Progress = Summary = NextSystem = NextDetail = string.Empty;
            IsComplete = IsNextRefuel = false;
            return;
        }

        Progress = $"{Count(route.VisitedCount)} / {Systems(route.Jumps.Count)}";
        Summary = $"{Systems(route.Jumps.Count)} · {Plural(route.RefuelCount, "refuel stop")} · {Plural(route.NeutronCount, "neutron star")}";
        var nextJump = route.Next;
        IsComplete = nextJump is null;
        NextSystem = nextJump?.System ?? string.Empty;
        NextDetail = nextJump is null ? "Route complete" : GalaxyTexts.Detail(nextJump);
        IsNextRefuel = nextJump?.Refuel ?? false;
    }

    /// <summary>
    /// Splits the rows into the two groups: "Not visited" in route order, "Visited" last ticked
    /// first. A tick changes one row: the groups follow it with one move each; a new route replaces
    /// them whole.
    /// </summary>
    private void Regroup(bool reset)
    {
        GalaxyJumpRow[] open = [], done = [];
        if (_route is { } route && _rows.Length > 0)
        {
            var visited = route.Visited;
            var openList = new List<GalaxyJumpRow>(Math.Max(0, _rows.Length - visited.Count));
            var doneList = new List<GalaxyJumpRow>(visited.Count);
            foreach (var row in _rows)
                (row.IsVisited ? doneList : openList).Add(row);

            var rank = new Dictionary<string, int>(visited.Count, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < visited.Count; i++)
                rank[visited[i]] = i;

            open = openList.ToArray();
            // OrderByDescending is stable: a system named twice on the route keeps its route order
            done = doneList.OrderByDescending(r => rank.GetValueOrDefault(r.System, -1)).ToArray();
        }

        foreach (var row in open)
            row.IsLastVisited = false;
        for (var i = 0; i < done.Length; i++)
            done[i].IsLastVisited = i == 0;

        if (reset)
        {
            NotVisited.ResetTo(open);
            Visited.ResetTo(done);
        }
        else
        {
            NotVisited.SyncTo(open);
            Visited.SyncTo(done);
        }

        NotVisitedCount = open.Length;
        VisitedCount = done.Length;
    }

    [RelayCommand]
    private void ToggleNotVisitedGroup() => IsNotVisitedExpanded = !IsNotVisitedExpanded;

    [RelayCommand]
    private void ToggleVisitedGroup() => IsVisitedExpanded = !IsVisitedExpanded;

    private IPluginSettings<GalaxyPlotterViewState>? _viewState;
    private Task _savingViewState = Task.CompletedTask;

    /// <summary>The pending saves of the groups' state; completes when the last one is written.</summary>
    internal Task SavingViewState => _savingViewState;

    /// <summary>Opens the groups as the commander left them. Constructor only: before the saves are wired.</summary>
    private void RestoreViewState(IPluginSettings<GalaxyPlotterViewState> viewState)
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

        var state = new GalaxyPlotterViewState { IsNotVisitedExpanded = IsNotVisitedExpanded, IsVisitedExpanded = IsVisitedExpanded };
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
                Trace.WriteLine($"Galaxy plotter: cannot save the groups' state: {ex.Message}");
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    /// <summary>Moves the head of a group to the other one: the next system to "Visited", the last visited back.</summary>
    [RelayCommand]
    private void ToggleVisited(GalaxyJumpRow? row)
    {
        if (row is { CanToggle: true })
            _service.SetVisited(row.System, !row.IsVisited);
    }

    private bool CanImportLink() => !IsBusy && !string.IsNullOrWhiteSpace(LinkText);

    [RelayCommand(CanExecute = nameof(CanImportLink))]
    private async Task ImportLink(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        Say("Fetching the route from Spansh…", false);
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

    private static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    private static string Systems(int count) => Plural(count, "system");

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Count(count)} {noun}s";

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
