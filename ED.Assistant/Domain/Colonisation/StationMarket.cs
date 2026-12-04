using System.Text.Json;

namespace ED.Assistant.Domain.Colonisation;

/// <summary>One commodity of a market, as Market.json lists it.</summary>
/// <param name="Key">"aluminium": matches <see cref="ConstructionResource.Key"/>.</param>
public sealed record MarketCommodity(string Key, string Name, int Stock, int BuyPrice);

/// <summary>The last market the commander opened: Market.json, written when the commodity screen opens.</summary>
public sealed record StationMarket(long MarketId, string StationName, string StarSystem, DateTime Timestamp,
	IReadOnlyList<MarketCommodity> Commodities)
{
	/// <summary>False for an empty file (the game truncates it before writing) or broken JSON.</summary>
	public static bool TryParse(ReadOnlySpan<byte> json, out StationMarket market)
	{
		market = null!;
		if (json.StartsWith("﻿"u8))
			json = json[3..];
		if (json.IsEmpty)
			return false;

		try
		{
			var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
			using var document = JsonDocument.ParseValue(ref reader);
			var root = document.RootElement;
			if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("MarketID", out var id) || !id.TryGetInt64(out var marketId))
				return false;

			var commodities = new List<MarketCommodity>();
			if (root.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Array)
			{
				foreach (var item in items.EnumerateArray())
				{
					if (Str(item, "Name") is not { Length: > 0 } symbol)
						continue;
					var key = ColonisationLog.Key(symbol);
					commodities.Add(new MarketCommodity(key, Str(item, "Name_Localised") ?? key,
						Math.Max(0, Int(item, "Stock")), Math.Max(0, Int(item, "BuyPrice"))));
				}
			}

			var timestamp = root.TryGetProperty("timestamp", out var t) && t.ValueKind == JsonValueKind.String && t.TryGetDateTime(out var date)
				? date.ToUniversalTime()
				: DateTime.MinValue;

			market = new StationMarket(marketId, Str(root, "StationName_Localised") ?? Str(root, "StationName") ?? string.Empty,
				Str(root, "StarSystem") ?? string.Empty, timestamp, commodities);
			return true;
		}
		catch (JsonException)
		{
			return false;
		}
	}

	private static string? Str(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

	private static int Int(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
}

/// <summary>A commodity a construction site needs that the market sells.</summary>
/// <param name="Buy">Tons worth buying here: what is left to deliver, up to the stock.</param>
public sealed record MarketMatch(string Key, string Name, int Remaining, int Stock, int BuyPrice, int Buy);

/// <summary>What a market offers a construction site, and one hold's worth of it.</summary>
/// <param name="HoldTons">A full hold (or less) of the commodities on sale, most needed first.</param>
/// <param name="HoldCost">What <paramref name="HoldTons"/> cost here.</param>
public sealed record ConstructionShopping(StationMarket Market, IReadOnlyList<MarketMatch> Matches, int HoldTons, long HoldCost)
{
	/// <summary>The needed commodities <paramref name="market"/> has in stock; empty for the site's own depot.</summary>
	public static ConstructionShopping For(ConstructionProject project, StationMarket market, int cargoCapacity)
	{
		ArgumentNullException.ThrowIfNull(project);
		ArgumentNullException.ThrowIfNull(market);

		if (market.MarketId == project.MarketId || !project.IsActive)
			return new ConstructionShopping(market, [], 0, 0);

		var onSale = new Dictionary<string, MarketCommodity>(StringComparer.Ordinal);
		foreach (var commodity in market.Commodities)
		{
			if (commodity.Stock > 0 && commodity.BuyPrice > 0)
				onSale.TryAdd(commodity.Key, commodity);
		}

		// The project's order: most tons still needed first
		var matches = new List<MarketMatch>();
		foreach (var resource in project.Resources)
		{
			if (resource.IsDone || !onSale.TryGetValue(resource.Key, out var commodity))
				continue;
			matches.Add(new MarketMatch(resource.Key, resource.Name, resource.Remaining, commodity.Stock, commodity.BuyPrice,
				Math.Min(resource.Remaining, commodity.Stock)));
		}

		int tons = 0;
		long cost = 0;
		var space = Math.Max(0, cargoCapacity);
		foreach (var match in matches)
		{
			if (tons >= space)
				break;
			var take = Math.Min(match.Buy, space - tons);
			tons += take;
			cost += (long)take * match.BuyPrice;
		}

		return new ConstructionShopping(market, matches, tons, cost);
	}
}
