using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.Spansh.Routes;
using ED.Assistant.Plugins.Spansh.Services;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

/// <summary>How the stop list is ordered. Only the view changes: the route is still flown in route order.</summary>
public enum StopOrder
{
    Route,
    ValueDescending,
    ValueAscending
}

/// <summary>
/// Expedition page: import a Spansh route (a results link or a CSV export) and follow it; stops
/// are ticked off as the journal arrives in them. The stops are split in two groups: "Not visited"
/// (the next stop first) and "Visited" (the last visited first). Only the head of a group can be
/// moved by hand. The service raises a change per tick, so the rows of the same route are only
/// re-marked and moved between the groups in place; a new route builds them once.
/// </summary>
public sealed partial class ExpeditionViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly IExpeditionService _service;
    private readonly IRouteFilePicker _picker;
    private IReadOnlyList<ExpeditionStop>? _shownStops;
    private Expedition? _expedition;

    // The rows in route order: built once per route, reused by every ordering and tick
    private ExpeditionStopRow[] _routeRows = [];

    /// <summary>Stops still to visit, the next one first (in route order).</summary>
    public RowCollection<ExpeditionStopRow> NotVisited { get; } = new();

    /// <summary>Stops already visited, the last visited first.</summary>
    public RowCollection<ExpeditionStopRow> Visited { get; } = new();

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

    /// <summary>"Not visited" starts open (the next stops are what the page is for), "Visited" collapsed.</summary>
    [ObservableProperty]
    public partial bool IsNotVisitedExpanded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsVisitedExpanded { get; set; }

    /// <summary>Clicking the VALUE header cycles route order → highest value first → lowest value first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValueHeader), nameof(ValueHeaderTip), nameof(IsSortedByValue))]
    public partial StopOrder Order { get; private set; } = StopOrder.Route;

    /// <summary>"VALUE", "VALUE ↓" or "VALUE ↑".</summary>
    public string ValueHeader => Order switch
    {
        StopOrder.ValueDescending => "VALUE ↓",
        StopOrder.ValueAscending => "VALUE ↑",
        _ => "VALUE"
    };

    public bool IsSortedByValue => Order != StopOrder.Route;

    /// <summary>"Sort by value, highest first" etc.: the VALUE header's tooltip.</summary>
    public string ValueHeaderTip => Order switch
    {
        StopOrder.Route => "Sort by value, highest first",
        StopOrder.ValueDescending => "Sort by value, lowest first",
        _ => "Back to route order"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRoute))]
    public partial ExpeditionDisplay Display { get; private set; } = ExpeditionDisplay.Hidden;

    public bool HasRoute => Display.IsVisible;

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

    public ExpeditionViewModel(IExpeditionService service, IRouteFilePicker picker,
        IPluginSettings<ExpeditionViewState> viewState)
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

    /// <summary>Shows <paramref name="expedition"/>. UI thread only.</summary>
    internal void Show(Expedition? expedition)
    {
        Display = ExpeditionDisplay.From(expedition);
        _expedition = expedition;

        if (expedition is null)
        {
            _shownStops = null;
            _routeRows = [];
            Regroup(reset: true);
            return;
        }

        // Ticking keeps the stops: only the marks change and a row moves between the groups
        var newRoute = !ReferenceEquals(expedition.Stops, _shownStops);
        if (newRoute)
        {
            _shownStops = expedition.Stops;
            var rows = new ExpeditionStopRow[expedition.Stops.Count];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = new ExpeditionStopRow(i, expedition.Stops[i]);
            _routeRows = rows;
        }

        // "Next" is the next stop along the route, whatever order the list is shown in
        var next = expedition.NextIndex;
        for (var i = 0; i < _routeRows.Length; i++)
        {
            var row = _routeRows[i];
            row.IsVisited = expedition.IsVisited(row.System);
            row.IsNext = i == next;
        }

        Regroup(reset: newRoute);
    }

    /// <summary>
    /// Splits the rows into the two groups: "Not visited" in route order, "Visited" last ticked
    /// first; then each group in the chosen order. A tick changes one row: the groups follow it
    /// with one move each, a new route or order replaces them whole.
    /// </summary>
    private void Regroup(bool reset)
    {
        ExpeditionStopRow[] open = [], done = [];
        if (_expedition is { } expedition && _routeRows.Length > 0)
        {
            var visited = expedition.Visited;
            var openList = new List<ExpeditionStopRow>(Math.Max(0, _routeRows.Length - visited.Count));
            var doneList = new List<ExpeditionStopRow>(visited.Count);
            foreach (var row in _routeRows)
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

        var notVisited = Ordered(open, Order);
        var visitedRows = Ordered(done, Order);
        if (reset)
        {
            NotVisited.ResetTo(notVisited);
            Visited.ResetTo(visitedRows);
        }
        else
        {
            NotVisited.SyncTo(notVisited);
            Visited.SyncTo(visitedRows);
        }

        NotVisitedCount = open.Length;
        VisitedCount = done.Length;
    }

    [RelayCommand]
    private void ToggleNotVisitedGroup() => IsNotVisitedExpanded = !IsNotVisitedExpanded;

    [RelayCommand]
    private void ToggleVisitedGroup() => IsVisitedExpanded = !IsVisitedExpanded;

    private IPluginSettings<ExpeditionViewState>? _viewState;
    private Task _savingViewState = Task.CompletedTask;

    /// <summary>The pending saves of the groups' state; completes when the last one is written.</summary>
    internal Task SavingViewState => _savingViewState;

    /// <summary>Opens the groups as the commander left them. Constructor only: before the saves are wired.</summary>
    private void RestoreViewState(IPluginSettings<ExpeditionViewState> viewState)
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

        var state = new ExpeditionViewState { IsNotVisitedExpanded = IsNotVisitedExpanded, IsVisitedExpanded = IsVisitedExpanded };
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
                Trace.WriteLine($"Expedition: cannot save the groups' state: {ex.Message}");
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    [RelayCommand]
    private void SortByValue()
    {
        Order = Order switch
        {
            StopOrder.Route => StopOrder.ValueDescending,
            StopOrder.ValueDescending => StopOrder.ValueAscending,
            _ => StopOrder.Route
        };
        Regroup(reset: true);
    }

    /// <summary>The same row objects, re-ordered; equal values keep their group order (OrderBy is stable).</summary>
    internal static IReadOnlyList<ExpeditionStopRow> Ordered(ExpeditionStopRow[] rows, StopOrder order) => order switch
    {
        StopOrder.ValueDescending => rows.OrderByDescending(r => r.Stop.Value).ToArray(),
        StopOrder.ValueAscending => rows.OrderBy(r => r.Stop.Value).ToArray(),
        _ => rows
    };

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

    /// <summary>Moves the head of a group to the other one: the next stop to "Visited", the last visited back.</summary>
    [RelayCommand]
    private void ToggleVisited(ExpeditionStopRow? row)
    {
        if (row is { CanToggle: true })
            _service.SetVisited(row.System, !row.IsVisited);
    }

    private void Say(string message, bool isError)
    {
        Message = message;
        IsError = isError;
    }

    private static string Systems(int count) =>
        count == 1 ? "1 system" : count.ToString("#,0", CultureInfo.InvariantCulture) + " systems";

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
