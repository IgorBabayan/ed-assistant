using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.TradeRoute.Routes;

namespace ED.Assistant.Plugins.TradeRoute.ViewModels;

/// <summary>
/// One hop of a loop, as Spansh shows it: from, to, distance, commodity, buy and sell prices, profit per tonne,
/// supply, demand, and how old the source market's prices are. Every text is made once; only the age is
/// refreshed, when the page is shown again.
/// </summary>
public sealed partial class TradeHopRow : ObservableObject
{
    public TradeHopRow(TradeHop hop, DateTimeOffset now)
    {
        Hop = hop;
        Distance = TradeTexts.LightYears(hop.Distance);
        BuyPrice = TradeTexts.Count(hop.BuyPrice);
        SellPrice = TradeTexts.Count(hop.SellPrice);
        Profit = TradeTexts.Count(hop.Profit);
        Supply = TradeTexts.Count(hop.Supply);
        Demand = TradeTexts.Count(hop.Demand);
        UpdatedTip = hop.Source.PricesUpdated is { } at
            ? "Prices at " + hop.Source.Station + " reported " + at.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
            : "Spansh doesn't say when these prices were reported";
        Updated = TradeTexts.Age(hop.Source.PricesUpdated, now);
    }

    public TradeHop Hop { get; }

    public string SourceStation => Hop.Source.Station;
    public string SourceSystem => Hop.Source.System;
    public string DestinationStation => Hop.Destination.Station;
    public string DestinationSystem => Hop.Destination.System;
    public string Commodity => Hop.Commodity;

    /// <summary>"16.13" light years.</summary>
    public string Distance { get; }

    /// <summary>Credits per tonne at the source.</summary>
    public string BuyPrice { get; }

    /// <summary>Credits per tonne at the destination.</summary>
    public string SellPrice { get; }

    public string Profit { get; }
    public string Supply { get; }
    public string Demand { get; }

    /// <summary>"4 hours ago": the age of the source market's prices, the ones the hop is bought at.</summary>
    [ObservableProperty]
    public partial string Updated { get; private set; }

    public string UpdatedTip { get; }

    /// <summary>Ages the prices to <paramref name="now"/>; nothing is raised when the text stays the same.</summary>
    internal void RefreshAge(DateTimeOffset now) => Updated = TradeTexts.Age(Hop.Source.PricesUpdated, now);
}
