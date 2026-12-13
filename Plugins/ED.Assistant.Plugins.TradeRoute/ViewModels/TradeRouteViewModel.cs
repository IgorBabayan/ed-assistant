using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.TradeRoute.Routes;
using ED.Assistant.Plugins.TradeRoute.Services;

namespace ED.Assistant.Plugins.TradeRoute.ViewModels;

/// <summary>
/// Trade route page: import a Spansh milk run from its results link and list its loops as Spansh groups them,
/// each a card (styled like the Exobiology route's groups) that opens to its hops: from, to, distance, commodity,
/// buy and sell prices, profit per tonne, supply, demand and the prices' age. Rows are built once per import;
/// opening a loop builds only its few hops.
/// </summary>
public sealed partial class TradeRouteViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly ITradeRouteService _service;
    private readonly IPluginSettings<TradeRouteViewState> _viewState;
    private MilkRun? _route;
    private Task _savingViewState = Task.CompletedTask;

    // The saved open loops belong to the route kept between runs; a route imported afterwards starts over
    private bool _restoring = true;

    /// <summary>The loops in Spansh's order (the most profitable first).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoops))]
    public partial IReadOnlyList<TradeLoopRow> Loops { get; private set; } = [];

    public bool HasLoops => Loops.Count > 0;

    [ObservableProperty]
    public partial bool HasRoute { get; private set; }

    /// <summary>"10 loops · best 18,306 Cr/t a lap".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    /// <summary>"Imported 13 Dec 2026 10:16", under the summary: how old the whole search is.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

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

    public TradeRouteViewModel(ITradeRouteService service, IPluginSettings<TradeRouteViewState> viewState)
        : this(service, viewState, () => TimeProvider.System.GetUtcNow()) { }

    internal TradeRouteViewModel(ITradeRouteService service, IPluginSettings<TradeRouteViewState> viewState, Func<DateTimeOffset> now)
    {
        _service = service;
        _viewState = viewState;
        Now = now;
        _service.Changed += OnRouteChanged;
        Show(_service.Current);
    }

    /// <summary>The clock the prices' age is told by.</summary>
    internal Func<DateTimeOffset> Now { get; }

    /// <summary>Runs a change of bound properties on the UI thread; tests run it inline.</summary>
    internal Action<Action> OnUIThread { get; set; } = Post;

    /// <summary>The pending saves of the open loops; completes when the last one is written.</summary>
    internal Task SavingViewState => _savingViewState;

    // The route follows the service's own events, not the journal
    public Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Prices age while other pages are open: tell their age again.</summary>
    public void OnNavigatedTo()
    {
        if (Loops.Count == 0)
            return;
        var now = Now();
        foreach (var loop in Loops)
            loop.RefreshAges(now);
    }

    public void Dispose() => _service.Changed -= OnRouteChanged;

    private void OnRouteChanged(object? sender, EventArgs e)
    {
        var current = _service.Current;
        OnUIThread(() => Show(current));
    }

    /// <summary>Shows <paramref name="route"/>: its loops are built once. UI thread only.</summary>
    internal void Show(MilkRun? route)
    {
        if (ReferenceEquals(route, _route) && !_restoring)
            return;

        var restoring = _restoring;
        _restoring = false;
        _route = route;
        HasRoute = route is not null;
        Title = route is null ? string.Empty
            : "Imported " + route.Imported.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        if (route is null)
        {
            Loops = [];
            Summary = string.Empty;
            return;
        }

        // The route kept between runs opens as it was left; a new one with only the best loop open
        var open = restoring ? _viewState.Current.ExpandedLoops : [0];
        var now = Now();
        var rows = new TradeLoopRow[route.Loops.Count];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = new TradeLoopRow(route.Loops[i], i, now, Array.IndexOf(open, i) >= 0, OnLoopToggled);
        Loops = rows;

        var best = 0;
        foreach (var loop in route.Loops)
            best = Math.Max(best, loop.Profit);
        Summary = $"{TradeTexts.Loops(rows.Length)} · best {TradeTexts.Count(best)} Cr/t a lap";

        if (!restoring)
            SaveViewState();
    }

    // Opening every loop at once saves once
    private bool _togglingAll;

    private void OnLoopToggled(TradeLoopRow loop)
    {
        if (!_togglingAll)
            SaveViewState();
    }

    /// <summary>Saves the open loops in the background, one save after another, so a click never waits for the disk.</summary>
    private void SaveViewState()
    {
        var open = new List<int>();
        foreach (var loop in Loops)
            if (loop.IsExpanded)
                open.Add(loop.Index);

        var state = new TradeRouteViewState { ExpandedLoops = [.. open] };
        if (state == _viewState.Current)
            return;

        var settings = _viewState;
        _savingViewState = _savingViewState.ContinueWith(async _ =>
        {
            try
            {
                await settings.SaveAsync(state);
            }
            catch (Exception ex)
            {
                // Only the open loops are lost: the page keeps working
                Trace.WriteLine($"Trade route: cannot save the open loops: {ex.Message}");
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
    }

    /// <summary>Opens every loop, or closes them all when every one is open.</summary>
    [RelayCommand]
    private void ToggleAll()
    {
        var open = Loops.Any(l => !l.IsExpanded);
        _togglingAll = true;
        try
        {
            foreach (var loop in Loops)
                loop.IsExpanded = open;
        }
        finally
        {
            _togglingAll = false;
        }
        SaveViewState();
    }

    private bool CanImportLink() => !IsBusy && !string.IsNullOrWhiteSpace(LinkText);

    [RelayCommand(CanExecute = nameof(CanImportLink))]
    private async Task ImportLink(CancellationToken cancellationToken = default)
    {
        IsBusy = true;
        Say("Fetching the milk run from Spansh…", false);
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

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
