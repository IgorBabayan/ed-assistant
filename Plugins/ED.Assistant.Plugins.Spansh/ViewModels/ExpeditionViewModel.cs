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
/// are ticked off as the journal arrives in them. The service raises a change per tick, so the
/// rows of the same route are only re-marked in place; a new route builds them once.
/// </summary>
public sealed partial class ExpeditionViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly IExpeditionService _service;
    private readonly IRouteFilePicker _picker;
    private IReadOnlyList<ExpeditionStop>? _shownStops;

    // The rows in route order: built once per route, reused by every ordering and tick
    private ExpeditionStopRow[] _routeRows = [];

    /// <summary>Replaced whole when a new route comes in: one change for the list, however long.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ExpeditionStopRow> Stops { get; private set; } = [];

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

    public ExpeditionViewModel(IExpeditionService service, IRouteFilePicker picker)
    {
        _service = service;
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

        if (expedition is null)
        {
            _shownStops = null;
            _routeRows = [];
            Stops = [];
            return;
        }

        // Ticking keeps the stops: only the marks change, and values never do, so neither does the order
        if (!ReferenceEquals(expedition.Stops, _shownStops))
        {
            _shownStops = expedition.Stops;
            var rows = new ExpeditionStopRow[expedition.Stops.Count];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = new ExpeditionStopRow(i, expedition.Stops[i]);
            _routeRows = rows;
            Stops = Ordered(rows, Order);
        }

        // "Next" is the next stop along the route, whatever order the list is shown in
        var next = expedition.NextIndex;
        for (var i = 0; i < _routeRows.Length; i++)
        {
            var row = _routeRows[i];
            row.IsVisited = expedition.IsVisited(row.System);
            row.IsNext = i == next;
        }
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
        Stops = Ordered(_routeRows, Order);
    }

    /// <summary>The same row objects, re-ordered; equal values keep their route order (OrderBy is stable).</summary>
    internal static IReadOnlyList<ExpeditionStopRow> Ordered(ExpeditionStopRow[] routeRows, StopOrder order) => order switch
    {
        StopOrder.ValueDescending => routeRows.OrderByDescending(r => r.Stop.Value).ToArray(),
        StopOrder.ValueAscending => routeRows.OrderBy(r => r.Stop.Value).ToArray(),
        _ => routeRows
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

    [RelayCommand]
    private void ToggleVisited(ExpeditionStopRow? row)
    {
        if (row is not null)
            _service.SetVisited(row.System, !row.IsVisited);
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
