using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.Spansh.Routes;
using ED.Assistant.Plugins.Spansh.Services;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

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

    /// <summary>Replaced whole when a new route comes in: one change for the list, however long.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ExpeditionStopRow> Stops { get; private set; } = [];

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
            Stops = [];
            return;
        }

        // Ticking keeps the stops: only the marks change
        if (!ReferenceEquals(expedition.Stops, _shownStops))
        {
            _shownStops = expedition.Stops;
            var rows = new ExpeditionStopRow[expedition.Stops.Count];
            for (var i = 0; i < rows.Length; i++)
                rows[i] = new ExpeditionStopRow(i, expedition.Stops[i]);
            Stops = rows;
        }

        var next = expedition.NextIndex;
        for (var i = 0; i < Stops.Count; i++)
        {
            var row = Stops[i];
            row.IsVisited = expedition.IsVisited(row.System);
            row.IsNext = i == next;
        }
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
