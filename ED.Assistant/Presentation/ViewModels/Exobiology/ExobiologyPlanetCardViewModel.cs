using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.ViewModels.Exobiology;

/// <summary>
/// One planet of the Exobiology page: its species split into "Collected" (sampled at least once)
/// and "Not Collected" (predictions and detected genera), after the page's filters.
/// </summary>
public sealed partial class ExobiologyPlanetCardViewModel : ObservableObject
{
	public ExobiologyPlanetCardViewModel(OrganicPlanetViewModel planet,
		IReadOnlyList<OrganicSignalViewModel> collected, IReadOnlyList<OrganicSignalViewModel> notCollected)
	{
		Planet = planet;
		Collected = collected;
		NotCollected = notCollected;
	}

	public OrganicPlanetViewModel Planet { get; }

	public IReadOnlyList<OrganicSignalViewModel> Collected { get; }

	public IReadOnlyList<OrganicSignalViewModel> NotCollected { get; }

	/// <summary>Cards start open; the page remembers the ones closed.</summary>
	[ObservableProperty]
	public partial bool IsExpanded { get; set; } = true;

	/// <summary>The "Collected" group is open; the page remembers the ones closed.</summary>
	[ObservableProperty]
	public partial bool IsCollectedExpanded { get; set; } = true;

	/// <summary>The "Not Collected" group is open; the page remembers the ones closed.</summary>
	[ObservableProperty]
	public partial bool IsNotCollectedExpanded { get; set; } = true;

	public int BodyId => Planet.BodyId;

	public string Name => Planet.Name;

	public string PlanetKind => Planet.PlanetKind;

	public int SignalCount => Planet.SignalCount;

	/// <summary>Species named on the body: sampled ones and predictions still possible.</summary>
	public int SpeciesCount => Planet.Signals.Count(s => s.IsCollected || s is { IsPrediction: true, IsExcluded: false });

	public string SamplesText => $"{Planet.CompletedCount} / {Planet.SignalCount}";

	public string ValueText => Planet.IsComplete ? $"Value: {Planet.ValueText}" : $"Range: {Planet.ValueText}";

	public int CollectedCount => Collected.Count;

	public int NotCollectedCount => NotCollected.Count;

	public bool HasCollected => Collected.Count > 0;

	public bool HasNotCollected => NotCollected.Count > 0;
}
