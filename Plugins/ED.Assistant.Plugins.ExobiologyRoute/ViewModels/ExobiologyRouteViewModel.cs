using System.Globalization;
using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>
/// Exobiology route page: import a Spansh body search (its link or a CSV export) and list its
/// planets: system, planet, biological signals. "Exclude collected" (on by default) hides the
/// planets Spansh already lists genuses for, i.e. someone has sampled them. Rows are built once per
/// import; the filter only picks among them.
/// </summary>
public sealed partial class ExobiologyRouteViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    private readonly IBioRouteService _service;
    private readonly IBioRouteFilePicker _picker;
    private BioRoute? _route;

    // Every planet of the route in Spansh's order, and those not sampled yet: built once per import
    private BioPlanetRow[] _all = [];
    private BioPlanetRow[] _notCollected = [];

    /// <summary>The rows shown: every planet, or only those not sampled yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlanets), nameof(IsFilteredEmpty))]
    public partial IReadOnlyList<BioPlanetRow> Planets { get; private set; } = [];

    public bool HasPlanets => Planets.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilteredEmpty))]
    public partial bool HasRoute { get; private set; }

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

    public ExobiologyRouteViewModel(IBioRouteService service, IBioRouteFilePicker picker)
    {
        _service = service;
        _picker = picker;
        _service.Changed += OnRouteChanged;
        Show(_service.Current);
    }

    /// <summary>Runs a change of bound properties on the UI thread; tests run it inline.</summary>
    internal Action<Action> OnUIThread { get; set; } = Post;

    // The list doesn't follow the journal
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

        _route = route;
        if (route is null)
        {
            _all = _notCollected = [];
        }
        else
        {
            var all = new BioPlanetRow[route.Planets.Count];
            var open = new BioPlanetRow[route.NotCollectedCount];
            var next = 0;
            for (var i = 0; i < all.Length; i++)
            {
                var row = new BioPlanetRow(route.Planets[i]);
                all[i] = row;
                if (!row.IsCollected)
                    open[next++] = row;
            }
            _all = all;
            _notCollected = open;
        }

        Title = route?.Name ?? string.Empty;
        HasRoute = route is not null;
        OnPropertyChanged(nameof(CanExcludeCollected));
        OnPropertyChanged(nameof(HasNoCollectedInfo));
        Refilter();
    }

    partial void OnExcludeCollectedChanged(bool value) => Refilter();

    /// <summary>Swaps the shown rows for the other prebuilt set: no row is rebuilt.</summary>
    private void Refilter()
    {
        var excluding = ExcludeCollected && CanExcludeCollected;
        Planets = excluding ? _notCollected : _all;
        Summary = _route is not { } route ? string.Empty
            : excluding ? $"{Count(Planets.Count)} of {PlanetCount(route.Planets.Count)} · {Count(route.CollectedCount)} sampled hidden"
            : $"{PlanetCount(route.Planets.Count)} in {Systems(route.SystemCount)}";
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

    private static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    private static string PlanetCount(int count) => count == 1 ? "1 planet" : Count(count) + " planets";

    private static string Systems(int count) => count == 1 ? "1 system" : Count(count) + " systems";

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
