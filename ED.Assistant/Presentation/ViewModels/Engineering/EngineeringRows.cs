using System.Globalization;
using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Presentation.ViewModels.Engineering;

/// <summary>A blueprint or experimental effect to pick for the selected module.</summary>
public sealed record CatalogOption(string Key, string Name, int MaxGrade, string Description)
{
	public override string ToString() => Name;
}

/// <summary>One line of the shopping list.</summary>
public sealed record GoalRow(string Id, string Module, string Detail, int Rolls, bool IsExperimental)
{
	/// <summary>"×4"; an experimental effect is applied once.</summary>
	public string RollsText { get; } = "×" + Rolls.ToString(CultureInfo.InvariantCulture);

	public string RollsTooltip { get; } = IsExperimental ? "Applications" : "Rolls at this grade";

	public static GoalRow From(EngineeringGoal goal)
	{
		if (goal.Experimental is not null)
		{
			var name = EngineeringCatalog.FindExperimental(goal.Experimental)?.Name ?? goal.Experimental;
			return new GoalRow(goal.Id, goal.Module, "Experimental · " + name, goal.Rolls, true);
		}

		var blueprint = EngineeringCatalog.FindBlueprint(goal.Blueprint)?.Name ?? goal.Blueprint ?? string.Empty;
		return new GoalRow(goal.Id, goal.Module,
			$"{blueprint} · Grade {goal.Grade.ToString(CultureInfo.InvariantCulture)}", goal.Rolls, false);
	}
}

/// <summary>A material the list needs: held against needed.</summary>
public sealed record NeedRow(string Symbol, string Name, string Description, int Have, int Needed, int Missing)
{
	public bool IsCovered => Missing == 0;

	/// <summary>"12 / 15".</summary>
	public string Amount { get; } = Have.ToString("N0", CultureInfo.InvariantCulture) + " / " +
	                                Needed.ToString("N0", CultureInfo.InvariantCulture);

	/// <summary>"3 missing" or "Enough".</summary>
	public string Status { get; } = Missing > 0
		? Missing.ToString("N0", CultureInfo.InvariantCulture) + " missing"
		: "Enough";

	public static NeedRow From(MaterialNeed need) => new(
		need.Material.Symbol,
		need.Material.Name,
		$"Grade {need.Material.Grade.ToString(CultureInfo.InvariantCulture)} {TypeName(need.Material.Type)} · {need.Material.Family}",
		need.Have, need.Needed, need.Missing);

	internal static string TypeName(MaterialType type) => type switch
	{
		MaterialType.Raw => "raw",
		MaterialType.Manufactured => "manufactured",
		_ => "encoded"
	};
}

/// <summary>"Trade 2 Tin for 6 Zinc" at a raw material trader.</summary>
public sealed record TradeRow(string Give, string Get, string Trader)
{
	public static TradeRow From(TradeSuggestion trade) => new(
		$"{trade.Give.ToString("N0", CultureInfo.InvariantCulture)} × {trade.From.Name}",
		$"{trade.Get.ToString("N0", CultureInfo.InvariantCulture)} × {trade.To.Name}",
		char.ToUpperInvariant(NeedRow.TypeName(trade.From.Type)[0]) + NeedRow.TypeName(trade.From.Type)[1..] + " trader");
}
