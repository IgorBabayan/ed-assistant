using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.MarketConnector.Carrier;

namespace ED.Assistant.Plugins.MarketConnector.Pages;

public sealed record CarrierCargoRow(string Name, string Tons, string Value, string Note);

public sealed record CarrierOrderRow(string Kind, string Name, string Tons, string Price, bool IsSale);

/// <summary>The fleet carrier as Frontier last described it: finances, tritium, space, cargo and market orders.</summary>
public sealed partial class CarrierPageViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    internal const int FuelCapacity = 1000;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly ICarrierData _data;

    [ObservableProperty] public partial bool HasCarrier { get; private set; }
    [ObservableProperty] public partial string Title { get; private set; } = "Fleet carrier";
    [ObservableProperty] public partial string Subtitle { get; private set; } = string.Empty;
    [ObservableProperty] public partial string Balance { get; private set; } = "—";
    [ObservableProperty] public partial string BalanceNote { get; private set; } = string.Empty;
    [ObservableProperty] public partial string Fuel { get; private set; } = "—";
    [ObservableProperty] public partial double FuelPercent { get; private set; }
    [ObservableProperty] public partial string FreeSpace { get; private set; } = "—";
    [ObservableProperty] public partial string CargoTons { get; private set; } = "—";
    [ObservableProperty] public partial IReadOnlyList<CarrierCargoRow> Cargo { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<CarrierOrderRow> Orders { get; private set; } = [];
    [ObservableProperty] public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsBusy { get; private set; }

    public bool HasCargo => Cargo.Count > 0;
    public bool HasOrders => Orders.Count > 0;

    public CarrierPageViewModel(ICarrierData data)
    {
        _data = data;
        _data.Changed += OnChanged;
        Show();
    }

    public void Dispose() => _data.Changed -= OnChanged;

    // The carrier comes from Frontier, not the journal
    public Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct) => Task.CompletedTask;

    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Show();
        else
            Dispatcher.UIThread.Post(Show);
    }

    private bool CanRefresh() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task Refresh()
    {
        IsBusy = true;
        try
        {
            await _data.RefreshAsync();
        }
        finally
        {
            IsBusy = false;
            Show();
        }
    }

    /// <summary>Fills the page from <see cref="ICarrierData.Current"/>. Tests call it directly.</summary>
    internal void Show()
    {
        Status = _data.LastResult ?? (_data.IsSignedIn
            ? "Open the carrier management screen in game (or press Refresh) to read your carrier from Frontier."
            : "Sign in to Frontier (Settings → Frontier) to read your fleet carrier.");

        if (_data.Current is not { } carrier)
        {
            HasCarrier = false;
            return;
        }

        HasCarrier = true;
        Title = carrier.Name == carrier.Callsign ? carrier.Callsign : $"{carrier.Name} ({carrier.Callsign})";
        Subtitle = string.Join(" · ", new[] { carrier.System, Words(carrier.State), Access(carrier.DockingAccess) }.Where(s => s.Length > 0));
        Balance = Credits(carrier.Balance);
        BalanceNote = carrier.Reserved > 0 ? $"{Credits(carrier.Available)} available, {Credits(carrier.Reserved)} reserved" : string.Empty;
        Fuel = $"{carrier.Fuel.ToString("#,0", Invariant)} / {FuelCapacity.ToString("#,0", Invariant)} t";
        FuelPercent = Math.Clamp(100.0 * carrier.Fuel / FuelCapacity, 0, 100);
        FreeSpace = Tons(carrier.FreeSpace);
        CargoTons = Tons(carrier.CargoTons);
        Cargo = [.. carrier.Cargo.Select(c => new CarrierCargoRow(c.Name, Tons(c.Tons), c.Value > 0 ? Credits(c.Value) : "—",
            c.IsStolen ? "Stolen" : c.IsMission ? "Mission" : string.Empty))];
        Orders = [.. carrier.Orders.Select(o => new CarrierOrderRow(
            o.IsSale ? "Selling" : "Buying",
            o.Name,
            o.IsSale ? Tons(o.Tons) : $"{Tons(o.Outstanding)} of {Tons(o.Tons)}",
            $"{o.Price.ToString("#,0", Invariant)} cr",
            o.IsSale))];
        OnPropertyChanged(nameof(HasCargo));
        OnPropertyChanged(nameof(HasOrders));
    }

    internal static string Tons(int tons) => $"{tons.ToString("#,0", Invariant)} t";

    /// <summary>"12,500 cr", "3.25 M cr", "1.2 B cr".</summary>
    internal static string Credits(long credits) => credits switch
    {
        >= 1_000_000_000 => $"{(credits / 1_000_000_000d).ToString("0.##", Invariant)} B cr",
        >= 1_000_000 => $"{(credits / 1_000_000d).ToString("0.##", Invariant)} M cr",
        _ => $"{credits.ToString("#,0", Invariant)} cr"
    };

    /// <summary>"normalOperation" → "Normal operation".</summary>
    internal static string Words(string camel)
    {
        if (string.IsNullOrEmpty(camel))
            return string.Empty;
        var text = string.Concat(camel.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string Access(string access) => access switch
    {
        "" => string.Empty,
        "all" => "Docking: everyone",
        "none" => "Docking: owner only",
        "friends" => "Docking: friends",
        "squadron" => "Docking: squadron",
        "squadronfriends" => "Docking: squadron and friends",
        _ => "Docking: " + access
    };
}
