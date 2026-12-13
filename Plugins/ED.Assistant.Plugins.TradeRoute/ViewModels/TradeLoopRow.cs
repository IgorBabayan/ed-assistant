using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.TradeRoute.Routes;

namespace ED.Assistant.Plugins.TradeRoute.ViewModels;

/// <summary>
/// A loop of the milk run, shown as a group card like the Exobiology route's groups: its header ("LOOP 1", the
/// profit per hop and the distance a lap, a pill with the profit a lap) opens and closes its hops.
/// </summary>
public sealed partial class TradeLoopRow : ObservableObject
{
    private readonly Action<TradeLoopRow>? _expandedChanged;

    /// <param name="index">The loop's place in Spansh's list, from 0.</param>
    /// <param name="expandedChanged">Told when the card is opened or closed, to keep it that way.</param>
    public TradeLoopRow(TradeLoop loop, int index, DateTimeOffset now, bool isExpanded = false, Action<TradeLoopRow>? expandedChanged = null)
    {
        Loop = loop;
        Index = index;
        IsExpanded = isExpanded;
        _expandedChanged = expandedChanged;

        var hops = new TradeHopRow[loop.Hops.Count];
        for (var i = 0; i < hops.Length; i++)
            hops[i] = new TradeHopRow(loop.Hops[i], now);
        Hops = hops;

        Title = $"LOOP {TradeTexts.Count(index + 1)}";
        Subtitle = $"{TradeTexts.Count(loop.AverageProfit)} CR PER TONNE PER HOP · {TradeTexts.LightYears(loop.TotalDistance)} LY A LAP · {TradeTexts.Hops(hops.Length).ToUpperInvariant()}";
        ProfitText = $"{TradeTexts.Count(loop.Profit)} Cr/t a lap";
    }

    public TradeLoop Loop { get; }

    public int Index { get; }

    /// <summary>The hops in flying order: a few at most, built once per import.</summary>
    public IReadOnlyList<TradeHopRow> Hops { get; }

    /// <summary>"LOOP 1".</summary>
    public string Title { get; }

    /// <summary>"9,153 CR PER TONNE PER HOP · 32.25 LY A LAP · 2 HOPS".</summary>
    public string Subtitle { get; }

    /// <summary>"18,306 Cr/t a lap", in the header's pill.</summary>
    public string ProfitText { get; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsExpandedChanged(bool value) => _expandedChanged?.Invoke(this);

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    internal void RefreshAges(DateTimeOffset now)
    {
        foreach (var hop in Hops)
            hop.RefreshAge(now);
    }
}
