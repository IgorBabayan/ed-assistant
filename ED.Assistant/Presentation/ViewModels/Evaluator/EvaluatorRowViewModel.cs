using System.Globalization;
using ED.Assistant.Presentation.Helpers.Evaluator;

namespace ED.Assistant.Presentation.ViewModels.Evaluator;

/// <summary>
/// One species of the Evaluator: collected (all three samples, unsold, from the database) or in
/// progress (one or two samples in the current system, not counted in the totals).
/// </summary>
public sealed class EvaluatorRowViewModel
{
	public string Key { get; init; } = string.Empty;

	public string Name { get; init; } = string.Empty;

	/// <summary>Catalog id of the species: its picture and spawn rules. Null when unknown.</summary>
	public int? GenusId { get; init; }

	public long? SystemAddress { get; init; }

	public int? BodyId { get; init; }

	/// <summary>Samples taken, 1…3.</summary>
	public int Samples { get; init; }

	public decimal BaseValue { get; init; }

	/// <summary>×5 for the first footfall on the body, otherwise ×1.</summary>
	public int Multiplier { get; init; } = 1;

	public decimal Total { get; init; }

	public string Distance { get; init; } = "—";

	/// <summary>Completed (collected rows) or last sample (in progress), UTC.</summary>
	public DateTime Date { get; init; }

	public bool IsCollected => Samples >= EvaluatorRows.SamplesPerSpecies;

	public bool HasBonus => Multiplier > 1;

	public decimal Bonus => Total - BaseValue;

	public string StatusText => IsCollected ? "Collected" : $"In progress {Samples}/{EvaluatorRows.SamplesPerSpecies}";

	public string BaseText => EvaluatorRows.Money(BaseValue);

	public string MultiplierText => $"×{Multiplier}";

	public string BonusText => EvaluatorRows.Money(Bonus);

	public string TotalText => EvaluatorRows.Money(Total);

	public string DateLabel => IsCollected ? "Collected" : "Last sample";

	public string DateText => Date == default
		? "—"
		: Date.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
}
