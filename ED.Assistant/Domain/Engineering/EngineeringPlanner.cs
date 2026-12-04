namespace ED.Assistant.Domain.Engineering;

/// <summary>
/// One line of the shopping list: rolls of a blueprint at a grade, or an experimental effect.
/// Stored as JSON, so it keeps the game's keys rather than catalog objects.
/// </summary>
public sealed record EngineeringGoal
{
	public string Id { get; init; } = Guid.NewGuid().ToString("N");
	public string Module { get; init; } = string.Empty;

	/// <summary>Blueprint key ("FSD_LongRange"); null for an experimental effect.</summary>
	public string? Blueprint { get; init; }

	public int Grade { get; init; }

	/// <summary>Experimental key ("special_fsd_heavy"); null for a blueprint grade.</summary>
	public string? Experimental { get; init; }

	/// <summary>Times the recipe is paid: rolls of the grade, or applications of the experimental.</summary>
	public int Rolls { get; init; } = 1;

	public static EngineeringGoal ForBlueprint(string module, string blueprint, int grade, int rolls) =>
		new() { Module = module, Blueprint = blueprint, Grade = grade, Rolls = Math.Max(1, rolls) };

	public static EngineeringGoal ForExperimental(string module, string experimental) =>
		new() { Module = module, Experimental = experimental, Rolls = 1 };

	/// <summary>The default rolls of a grade: 1 at grade 1 … 5 at grade 5.</summary>
	public static int DefaultRolls(int grade) => Math.Clamp(grade, 1, 5);

	/// <summary>The materials of one roll; empty when the key isn't in the catalog (data from an older version).</summary>
	public IReadOnlyList<Ingredient> Recipe() =>
		Experimental is not null
			? EngineeringCatalog.FindExperimental(Experimental)?.Ingredients ?? []
			: EngineeringCatalog.FindBlueprint(Blueprint) is { } blueprint && Grade >= 1 && Grade <= blueprint.MaxGrade
				? blueprint.Recipe(Grade)
				: [];
}

/// <summary>A material the list needs.</summary>
public sealed record MaterialNeed(EngineeringMaterial Material, int Needed, int Have)
{
	public int Missing => Math.Max(0, Needed - Have);
	public bool IsCovered => Missing == 0;
}

/// <param name="Needs">Every material the list uses, missing ones first, then by type and name.</param>
/// <param name="Trades">Material trader swaps that cover what's missing from what isn't needed.</param>
/// <param name="StillMissing">What's left to collect after those trades.</param>
public sealed record EngineeringPlan(
	IReadOnlyList<MaterialNeed> Needs,
	IReadOnlyList<TradeSuggestion> Trades,
	IReadOnlyList<MaterialNeed> StillMissing)
{
	public static EngineeringPlan Empty { get; } = new([], [], []);

	public bool IsReady => Needs.Count > 0 && Needs.All(n => n.IsCovered);
}

public static class EngineeringPlanner
{
	public static EngineeringPlan Plan(IEnumerable<EngineeringGoal> goals, MaterialInventory inventory)
	{
		var needed = new Dictionary<EngineeringMaterial, int>();
		foreach (var goal in goals)
		{
			foreach (var (symbol, count) in goal.Recipe())
			{
				if (EngineeringMaterials.Find(symbol) is { } material)
					needed[material] = needed.GetValueOrDefault(material) + count * goal.Rolls;
			}
		}

		if (needed.Count == 0)
			return EngineeringPlan.Empty;

		var needs = needed
			.Select(n => new MaterialNeed(n.Key, n.Value, inventory[n.Key.Symbol]))
			.OrderBy(n => n.IsCovered)
			.ThenBy(n => n.Material.Type)
			.ThenBy(n => n.Material.Name, StringComparer.Ordinal)
			.ToArray();

		var missing = needs.Where(n => !n.IsCovered).ToDictionary(n => n.Material, n => n.Missing);
		if (missing.Count == 0)
			return new EngineeringPlan(needs, [], []);

		// Everything held beyond what the list needs can be traded
		var surplus = new Dictionary<EngineeringMaterial, int>();
		foreach (var (symbol, count) in inventory.Counts)
		{
			if (EngineeringMaterials.Find(symbol) is not { } material)
				continue;
			var spare = count - needed.GetValueOrDefault(material);
			if (spare > 0)
				surplus[material] = spare;
		}

		var trades = MaterialTrader.Suggest(missing, surplus);
		var stillMissing = needs
			.Where(n => missing.ContainsKey(n.Material))
			.Select(n => n with { Have = n.Needed - missing[n.Material] })
			.ToArray();

		return new EngineeringPlan(needs, trades, stillMissing);
	}
}
