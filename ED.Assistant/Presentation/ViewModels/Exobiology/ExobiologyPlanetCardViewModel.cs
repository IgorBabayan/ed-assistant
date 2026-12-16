using System.Globalization;
using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.ViewModels.Exobiology;

/// <summary>
/// One planet of the Exobiology page: its species split into "Collected" (sampled at least once)
/// and "Not Collected" (predictions and detected genera), after the page's filters.
/// </summary>
public sealed partial class ExobiologyPlanetCardViewModel : ObservableObject
{
	public ExobiologyPlanetCardViewModel(OrganicPlanetViewModel planet,
		IReadOnlyList<OrganicSignalViewModel> collected, IReadOnlyList<OrganicSignalViewModel> notCollected,
		bool hidePartialPredictions = false)
	{
		Planet = planet;
		Collected = collected;
		NotCollected = notCollected;
		CollectedRows = ExobiologySpeciesGroupViewModel.Rows(collected);
		NotCollectedRows = ExobiologySpeciesGroupViewModel.Rows(notCollected);
		HidePartialPredictions = hidePartialPredictions;
		IsCollectedExpanded = collected.Count > 0;
	}

	/// <summary>Partial predictions are hidden: they count neither in the species nor in the value.</summary>
	public bool HidePartialPredictions { get; }

	public OrganicPlanetViewModel Planet { get; }

	public IReadOnlyList<OrganicSignalViewModel> Collected { get; }

	public IReadOnlyList<OrganicSignalViewModel> NotCollected { get; }

	/// <summary>
	/// <see cref="Collected"/> as listed: a species (<see cref="OrganicSignalViewModel"/>), or several of one genus
	/// (<see cref="ExobiologySpeciesGroupViewModel"/>).
	/// </summary>
	public IReadOnlyList<object> CollectedRows { get; }

	/// <summary><see cref="NotCollected"/> as listed, like <see cref="CollectedRows"/>.</summary>
	public IReadOnlyList<object> NotCollectedRows { get; }

	/// <summary>Cards start open; the page remembers the ones closed.</summary>
	[ObservableProperty]
	public partial bool IsExpanded { get; set; } = true;

	/// <summary>
	/// The "Collected" group is open; the page remembers the ones closed. A planet with nothing collected
	/// starts with it closed: an empty group has nothing to show.
	/// </summary>
	[ObservableProperty]
	public partial bool IsCollectedExpanded { get; set; }

	/// <summary>The "Not Collected" group is open; the page remembers the ones closed.</summary>
	[ObservableProperty]
	public partial bool IsNotCollectedExpanded { get; set; } = true;

	public int BodyId => Planet.BodyId;

	public string Name => Planet.Name;

	public string PlanetKind => Planet.PlanetKind;

	public int SignalCount => Planet.SignalCount;

	/// <summary>Species named on the body: sampled ones and predictions still possible.</summary>
	public int SpeciesCount => ExobiologyFilter.CountSpecies(Planet, HidePartialPredictions);

	public string SamplesText => $"{Planet.CompletedCount} / {Planet.SignalCount}";

	public string ValueText
	{
		get
		{
			var value = Planet.ValueTextFor(HidePartialPredictions);
			return Planet.IsComplete ? $"Value: {value}" : $"Range: {value}";
		}
	}

	public int CollectedCount => Collected.Count;

	public int NotCollectedCount => NotCollected.Count;

	/// <summary>The "Collected" card's pill: "2 species".</summary>
	public string CollectedSummary => SpeciesText(Collected.Count);

	/// <summary>The "Not Collected" card's pill: "3 species".</summary>
	public string NotCollectedSummary => SpeciesText(NotCollected.Count);

	public bool HasCollected => Collected.Count > 0;

	public bool HasNotCollected => NotCollected.Count > 0;

	private static string SpeciesText(int count) => count.ToString(CultureInfo.InvariantCulture) + " species";
}
