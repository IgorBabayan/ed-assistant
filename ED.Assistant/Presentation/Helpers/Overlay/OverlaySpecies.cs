using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>A species still to collect on a body: being sampled, predicted, or only its genus known.</summary>
/// <param name="Name">"Bacterium Cerbrus"; "Fungoida (species unknown)" when only the genus is known.</param>
/// <param name="Status">"1/3", "Predicted" or "Genus".</param>
/// <param name="Detail">"1.69 M · 500 m": value and the distance between samples, what is known of them.</param>
public sealed record OverlaySpecies(string Name, string Status, string Detail, bool IsInProgress)
{
	public bool HasDetail => Detail.Length > 0;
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
	/// In progress first, then the predictions, most valuable first. Collected species, the ones the surface scan
	/// excluded, the partial predictions ("Possible": the body's data only partly fits) and the bare "Biological"
	/// placeholder (nothing known yet) are left out.
	/// </summary>
	internal static OverlaySpeciesList From(OrganicPlanetViewModel planet)
	{
		var open = planet.Signals
			.Where(s => !s.IsExcluded && !s.IsPartialPrediction && !s.IsComplete && !IsPlaceholder(s))
			.OrderBy(s => s.CollectedCount > 0 ? 0 : 1)
			.ThenByDescending(s => s.Value)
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

		return new OverlaySpecies(signal.DisplayName, status, detail, inProgress);
	}

	// The builder's catch-all row when a body has signals and nothing else is known: the dots already say it
	private static bool IsPlaceholder(OrganicSignalViewModel signal) =>
		!signal.IsPrediction && signal.CollectedCount == 0 && signal.Name == "—" && signal.Type == "Biological";

	private static string? Known(string text) => string.IsNullOrWhiteSpace(text) || text == "—" ? null : text;
}
