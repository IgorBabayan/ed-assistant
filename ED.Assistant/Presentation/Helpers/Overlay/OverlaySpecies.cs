using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>A species' value colour, as on the Exobiology page: green over 10 M Cr, yellow from 5 to 10 M Cr.</summary>
public enum OverlayValueTier
{
	High,
	Medium,
	Other
}

/// <summary>A species still to collect on a body: being sampled, predicted, or only its genus known.</summary>
/// <param name="Name">"Bacterium Cerbrus"; "Fungoida (species unknown)" when only the genus is known.</param>
/// <param name="Status">"1/3", "Predicted" or "Genus".</param>
/// <param name="Detail">"1.69 M · 500 m": value and the distance between samples, what is known of them.</param>
/// <param name="Tier">The value colour (<see cref="OrganicSignalViewModel.IsHighValue"/>, <see cref="OrganicSignalViewModel.IsMediumValue"/>).</param>
public sealed record OverlaySpecies(string Name, string Status, string Detail, bool IsInProgress,
	OverlayValueTier Tier = OverlayValueTier.Other)
{
	public bool HasDetail => Detail.Length > 0;

	/// <summary>Over 10 M Cr: green.</summary>
	public bool IsHighValue => Tier == OverlayValueTier.High;

	/// <summary>5 – 10 M Cr: yellow.</summary>
	public bool IsMediumValue => Tier == OverlayValueTier.Medium;
}

/// <summary>A body's species still to collect, with value equality so an unchanged list isn't posted again.</summary>
public sealed class OverlaySpeciesList : IEquatable<OverlaySpeciesList>
{
	/// <summary>More lines than this would make the popup too tall: "+2 more" says the rest.</summary>
	public const int MaxShown = 4;

	public static OverlaySpeciesList Empty { get; } = new([], 0);

	public OverlaySpeciesList(IReadOnlyList<OverlaySpecies> items, int more)
	{
		Items = items;
		More = more;
	}

	public IReadOnlyList<OverlaySpecies> Items { get; }

	/// <summary>Species not shown (past <see cref="MaxShown"/>).</summary>
	public int More { get; }

	public bool HasItems => Items.Count > 0;
	public bool HasMore => More > 0;
	public string MoreText => $"+{More} more";

	public bool Equals(OverlaySpeciesList? other) =>
		other is not null && (ReferenceEquals(this, other) || More == other.More && Items.SequenceEqual(other.Items));

	public override bool Equals(object? obj) => Equals(obj as OverlaySpeciesList);

	public override int GetHashCode() => HashCode.Combine(Items.Count, More);
}

/// <summary>
/// The species still to collect per body, from the same builder as the Exobiology page (its predictions from the
/// genus catalogue and the surface scan included), so the popup and the page agree.
/// </summary>
internal static class OverlaySpeciesBuilder
{
	public static IReadOnlyDictionary<int, OverlaySpeciesList> Build(JournalState state, IReadOnlyList<Genus> catalog)
	{
		var planets = ExobiologyDisplayBuilder.Build(state, catalog);
		if (planets.Count == 0)
			return Empty;

		var species = new Dictionary<int, OverlaySpeciesList>(planets.Count);
		foreach (var planet in planets)
			species[planet.BodyId] = From(planet);
		return species;
	}

	private static readonly IReadOnlyDictionary<int, OverlaySpeciesList> Empty = new Dictionary<int, OverlaySpeciesList>();

	/// <summary>
	/// By value colour: high (green) first, then medium (yellow), then the rest; most valuable first within each,
	/// and at equal value the one being sampled first. Collected species, the ones the surface scan excluded, the partial
	/// predictions ("Possible": the body's data only partly fits) and the bare "Biological" placeholder (nothing
	/// known yet) are left out.
	/// </summary>
	internal static OverlaySpeciesList From(OrganicPlanetViewModel planet)
	{
		var open = planet.Signals
			.Where(s => !s.IsExcluded && !s.IsPartialPrediction && !s.IsComplete && !IsPlaceholder(s))
			.OrderBy(Tier)
			.ThenByDescending(s => s.Value)
			.ThenBy(s => s.CollectedCount > 0 ? 0 : 1)
			.ToList();
		if (open.Count == 0)
			return OverlaySpeciesList.Empty;

		var shown = new OverlaySpecies[Math.Min(open.Count, OverlaySpeciesList.MaxShown)];
		for (var i = 0; i < shown.Length; i++)
			shown[i] = Line(open[i]);
		return new OverlaySpeciesList(shown, open.Count - shown.Length);
	}

	private static OverlaySpecies Line(OrganicSignalViewModel signal)
	{
		var inProgress = !signal.IsPrediction && signal.CollectedCount > 0;
		var status = inProgress ? signal.SampleProgressText
			: signal.IsPrediction ? "Predicted"
			: "Genus";

		var value = Known(signal.BaseValue);
		var distance = Known(signal.Distance);
		var detail = value is not null && distance is not null ? $"{value} · {distance}" : value ?? distance ?? string.Empty;

		return new OverlaySpecies(signal.DisplayName, status, detail, inProgress, Tier(signal));
	}

	/// <summary>The Exobiology page's value colour (excluded species have none).</summary>
	internal static OverlayValueTier Tier(OrganicSignalViewModel signal) =>
		signal.IsHighValue ? OverlayValueTier.High
		: signal.IsMediumValue ? OverlayValueTier.Medium
		: OverlayValueTier.Other;

	// The builder's catch-all row when a body has signals and nothing else is known: the dots already say it
	private static bool IsPlaceholder(OrganicSignalViewModel signal) =>
		!signal.IsPrediction && signal.CollectedCount == 0 && signal.Name == "—" && signal.Type == "Biological";

	private static string? Known(string text) => string.IsNullOrWhiteSpace(text) || text == "—" ? null : text;
}
