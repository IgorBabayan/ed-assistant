namespace ED.Assistant.Domain.Engineering;

/// <summary>One trade at a material trader: pay <see cref="Give"/> of one material for <see cref="Get"/> of another.</summary>
public sealed record TradeSuggestion(EngineeringMaterial From, int Give, EngineeringMaterial To, int Get);

/// <summary>
/// Material trader exchange rates. Within a family a grade up costs 6 to 1 and a grade down gives
/// 1 to 3; another family of the same type costs a further 6 to 1 at the same grade. Raw,
/// manufactured and encoded materials each have their own trader and don't mix.
/// </summary>
public static class MaterialTrader
{
	/// <summary>
	/// The smallest trade from <paramref name="from"/> to <paramref name="to"/>: pay
	/// <c>Give</c>, receive <c>Get</c>. Null when no trader swaps them.
	/// </summary>
	public static (int Give, int Get)? Rate(EngineeringMaterial from, EngineeringMaterial to)
	{
		if (from.Type != to.Type || string.Equals(from.Symbol, to.Symbol, StringComparison.OrdinalIgnoreCase))
			return null;

		var across = from.Family == to.Family ? 1 : 6;
		var steps = to.Grade - from.Grade;
		return steps >= 0
			? (across * Pow(6, steps), 1)
			: (across, Pow(3, -steps));
	}

	/// <summary>
	/// What a unit of <paramref name="material"/> is worth in grade 1 units of its family when
	/// traded down (1, 3, 9, 27, 81): trades are compared by how much of this they lose.
	/// </summary>
	internal static double Worth(EngineeringMaterial material) => Pow(3, material.Grade - 1);

	/// <summary>
	/// Trades that cover <paramref name="missing"/> from <paramref name="surplus"/>, losing as little
	/// as possible: trading down in a family first (lossless), then up, then across families.
	/// Rarer missing materials are covered first. Updates both dictionaries with what's left.
	/// </summary>
	public static IReadOnlyList<TradeSuggestion> Suggest(Dictionary<EngineeringMaterial, int> missing,
		Dictionary<EngineeringMaterial, int> surplus)
	{
		var trades = new List<TradeSuggestion>();
		foreach (var target in missing.Keys
			         .OrderByDescending(m => m.Grade)
			         .ThenBy(m => m.Name, StringComparer.Ordinal)
			         .ToArray())
		{
			var remaining = missing[target];
			while (remaining > 0 && Cheapest(target, surplus) is { } best)
			{
				var (source, give, get) = best;
				var lots = Math.Min((remaining + get - 1) / get, surplus[source] / give);
				trades.Add(new TradeSuggestion(source, lots * give, target, lots * get));

				surplus[source] -= lots * give;
				if (surplus[source] == 0)
					surplus.Remove(source);
				remaining -= lots * get;
			}

			if (remaining > 0)
				missing[target] = remaining;
			else
				missing.Remove(target);
		}
		return trades;
	}

	private static (EngineeringMaterial Source, int Give, int Get)? Cheapest(EngineeringMaterial target,
		Dictionary<EngineeringMaterial, int> surplus)
	{
		(EngineeringMaterial Source, int Give, int Get)? best = null;
		var bestCost = double.MaxValue;
		var bestSurplus = 0;

		foreach (var (source, available) in surplus)
		{
			if (Rate(source, target) is not { } rate || available < rate.Give)
				continue;
			var (give, get) = rate;

			// Worth paid per unit received
			var cost = give * Worth(source) / get;
			if (cost < bestCost ||
			    (cost == bestCost && (available > bestSurplus ||
			                          (available == bestSurplus && string.CompareOrdinal(source.Symbol, best!.Value.Source.Symbol) < 0))))
			{
				best = (source, give, get);
				bestCost = cost;
				bestSurplus = available;
			}
		}
		return best;
	}

	private static int Pow(int value, int exponent)
	{
		var result = 1;
		for (var i = 0; i < exponent; i++)
			result *= value;
		return result;
	}
}
