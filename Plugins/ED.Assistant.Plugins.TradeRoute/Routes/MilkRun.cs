namespace ED.Assistant.Plugins.TradeRoute.Routes;

/// <summary>A station's market on a loop: where it is, and when its prices were last reported.</summary>
/// <param name="DistanceToArrival">Light seconds from the system's arrival star.</param>
/// <param name="PricesUpdated">When the market's prices were last reported; null when Spansh doesn't say.</param>
public sealed record TradeMarket(string Station, string System, long MarketId, double DistanceToArrival, DateTimeOffset? PricesUpdated);

/// <summary>
/// One hop of a loop: buy <see cref="Commodity"/> at <see cref="Source"/> for <see cref="BuyPrice"/>, fly
/// <see cref="Distance"/> light years and sell it at <see cref="Destination"/> for <see cref="SellPrice"/>.
/// </summary>
/// <param name="Supply">What the source market has for sale.</param>
/// <param name="Demand">What the destination market wants.</param>
public sealed record TradeHop(TradeMarket Source, TradeMarket Destination, string Commodity, double Distance,
    int BuyPrice, int SellPrice, int Profit, int Supply, int Demand);

/// <summary>A milk run loop: its hops in flying order, back to where it started.</summary>
/// <param name="Profit">Credits per tonne for one lap.</param>
/// <param name="AverageProfit">Credits per tonne per hop, on average.</param>
/// <param name="TotalDistance">Light years flown in one lap.</param>
public sealed record TradeLoop(int Profit, int AverageProfit, double TotalDistance, IReadOnlyList<TradeHop> Hops);

/// <summary>An imported Spansh milk run: its loops, the most profitable first as Spansh lists them.</summary>
/// <param name="Source">The results link it was imported from.</param>
public sealed record MilkRun(string Name, string Source, DateTime Imported, IReadOnlyList<TradeLoop> Loops);
