namespace ED.Assistant.Presentation.ViewModels.System;

public sealed partial class OrganicSignalViewModel : ObservableObject
{
	public const int SamplesPerSpecies = 3;

	public const string PredictedType = "Predicted";

	/// <summary>A prediction the body only possibly matches: more scan data is needed to confirm it.</summary>
	public const string PartialPredictionType = "Predicted (partial)";

	public bool IsFirstUncollected { get; set; }
	
	public string Type { get; init; } = string.Empty;
	public string Name { get; init; } = "—";

	public int CollectedCount { get; init; }

	public string BaseValue { get; init; } = "—";
	public string Distance { get; init; } = "—";

	public bool IsPrediction { get; init; }
	public bool IsExcluded { get; init; }

	/// <summary>Shown as "Predicted (partial)": not excluded, and no genus detected for it yet.</summary>
	public bool IsPartialPrediction => IsPrediction && !IsExcluded && Type == PartialPredictionType;

	public string SpeciesId { get; init; } = string.Empty;
	public string GenusId { get; init; } = string.Empty;

	public int? BiologyId { get; init; }

	public IReadOnlyList<OrganicSpawnRuleViewModel> SpawnRules { get; init; } = [];

	public bool HasDetails => BiologyId is not null;

	public decimal Value { get; init; }

	public bool IsMediumValue =>
		!IsExcluded &&
		Value is >= 5_000_000 and <= 10_000_000;

	public bool IsHighValue =>
		!IsExcluded &&
		Value > 10_000_000;

	/// <summary>The value colour as a sort key: 0 green (<see cref="IsHighValue"/>), 1 yellow (<see cref="IsMediumValue"/>), 2 the rest.</summary>
	public int ValueRank => IsHighValue ? 0 : IsMediumValue ? 1 : 2;
	
	public string BiologyType { get; init; } = string.Empty;

	/// <summary>Details shown under the row. Kept by the page across journal updates.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ImageId))]
	public partial bool IsExpanded { get; set; }

	/// <summary>The picture is only loaded once the row is opened.</summary>
	public int? ImageId => IsExpanded ? BiologyId : null;

	/// <summary>Identifies the row on its body across rebuilds.</summary>
	public string Key => string.IsNullOrWhiteSpace(SpeciesId) ? "genus:" + Type : SpeciesId;

	/// <summary>Sampled at least once: listed under "Collected".</summary>
	public bool IsCollected => !IsPrediction && CollectedCount > 0;

	/// <summary>All three samples taken.</summary>
	public bool IsComplete => CollectedCount >= SamplesPerSpecies;

	/// <summary>The genus, for the Type filter: "Bacterium", "Stratum".</summary>
	public string Genus => !string.IsNullOrWhiteSpace(BiologyType) ? BiologyType : Type;

	public string DisplayName => Name == "—" ? $"{Type} (species unknown)" : Name;

	/// <summary>Samples taken, clamped to 0 – <see cref="SamplesPerSpecies"/>.</summary>
	public int SamplesTaken => Math.Clamp(CollectedCount, 0, SamplesPerSpecies);

	public string SamplesText => $"{SamplesTaken} / {SamplesPerSpecies}";

	/// <summary>Compact counter next to the progress segments: "2/3".</summary>
	public string SampleProgressText => $"{SamplesTaken}/{SamplesPerSpecies}";

	/// <summary>Progress segments: filled once that sample has been taken.</summary>
	public bool HasFirstSample => SamplesTaken >= 1;
	public bool HasSecondSample => SamplesTaken >= 2;
	public bool HasThirdSample => SamplesTaken >= 3;

	public string StatusText => IsComplete ? "Collected"
		: CollectedCount > 0 ? $"In progress {CollectedCount}/{SamplesPerSpecies}"
		: IsExcluded ? Type
		: IsPrediction ? (Type.StartsWith("Predicted", StringComparison.Ordinal) ? Type : "Predicted")
		: "Genus detected";

	/// <summary>Colour of the status pill: complete, progress, excluded, predicted or detected.</summary>
	public string StatusKind => IsComplete ? "complete"
		: CollectedCount > 0 ? "progress"
		: IsExcluded ? "excluded"
		: IsPrediction ? "predicted"
		: "detected";
}

public sealed class OrganicSpawnRuleViewModel
{
	public string Title { get; init; } = string.Empty;

	public string Description { get; init; } = string.Empty;
}