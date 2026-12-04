using ED.Assistant.Presentation.ViewModels.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.Helpers.Exobiology;

/// <summary>Search, status, type and sort of the Exobiology page.</summary>
public static class ExobiologyFilter
{
	public const string All = "All";

	public const string StatusCollected = "Collected";
	public const string StatusNotCollected = "Not collected";

	public const string SortPlanet = "Planet";
	public const string SortValue = "Value";
	public const string SortSignals = "Signals";
	public const string SortCompletion = "Completion";

	public static IReadOnlyList<string> Statuses { get; } = [All, StatusCollected, StatusNotCollected];

	public static IReadOnlyList<string> Sorts { get; } = [SortPlanet, SortValue, SortSignals, SortCompletion];

	public static IReadOnlyList<ExobiologyPlanetCardViewModel> Apply(IEnumerable<OrganicPlanetViewModel> planets,
		string? search, string? status, string? genus, string? sort, bool hideExcluded, bool hidePartialPredictions = false)
	{
		var text = search?.Trim() ?? string.Empty;
		var cards = new List<ExobiologyPlanetCardViewModel>();

		foreach (var planet in planets)
		{
			// A planet that matches the search shows all its species
			var planetMatches = text.Length == 0 || planet.Name.Contains(text, StringComparison.OrdinalIgnoreCase);

			var rows = planet.Signals.Where(s =>
				(!hideExcluded || !s.IsExcluded) &&
				(!hidePartialPredictions || !s.IsPartialPrediction) &&
				(string.IsNullOrEmpty(genus) || genus == All || string.Equals(s.Genus, genus, StringComparison.OrdinalIgnoreCase)) &&
				(planetMatches || s.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase)));

			var collected = status == StatusNotCollected ? Array.Empty<OrganicSignalViewModel>() : rows.Where(s => s.IsCollected).ToArray();
			var notCollected = status == StatusCollected ? Array.Empty<OrganicSignalViewModel>() : rows.Where(s => !s.IsCollected).ToArray();

			// Without filters every body with signals is shown, even with nothing named yet
			var filtering = text.Length > 0 || (status is not null && status != All) || (genus is not null && genus != All);
			if (filtering && collected.Length == 0 && notCollected.Length == 0)
				continue;

			cards.Add(new ExobiologyPlanetCardViewModel(planet, collected, notCollected, hidePartialPredictions));
		}

		var byName = StringComparer.CurrentCultureIgnoreCase;
		return sort switch
		{
			SortValue => [.. cards.OrderByDescending(c => MaxValue(c.Planet, hidePartialPredictions)).ThenBy(c => c.Name, byName)],
			SortSignals => [.. cards.OrderByDescending(c => c.SignalCount).ThenBy(c => c.Name, byName)],
			SortCompletion => [.. cards.OrderByDescending(c => Completion(c.Planet)).ThenBy(c => c.Name, byName)],
			_ => [.. cards.OrderBy(c => c.Name, byName)]
		};
	}

	/// <summary>"All" and the genera present, for the Type filter.</summary>
	public static IReadOnlyList<string> Genera(IEnumerable<OrganicPlanetViewModel> planets) =>
	[
		All,
		.. planets.SelectMany(p => p.Signals)
			.Select(s => s.Genus)
			.Where(g => !string.IsNullOrWhiteSpace(g) && !g.StartsWith("Predicted", StringComparison.Ordinal)
			            && !g.StartsWith("Excluded", StringComparison.Ordinal))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Order(StringComparer.CurrentCultureIgnoreCase)
	];

	/// <summary>
	/// Species named on the body: sampled ones and predictions still possible. Hidden partial predictions
	/// are left out, as they are of the value.
	/// </summary>
	public static int CountSpecies(OrganicPlanetViewModel planet, bool hidePartialPredictions)
	{
		var count = 0;
		foreach (var s in planet.Signals)
		{
			if (s.IsCollected || (s is { IsPrediction: true, IsExcluded: false } && !(hidePartialPredictions && s.IsPartialPrediction)))
				count++;
		}

		return count;
	}

	private static decimal MaxValue(OrganicPlanetViewModel planet, bool hidePartialPredictions) =>
		planet.Signals.Where(s => !s.IsExcluded && !(hidePartialPredictions && s.IsPartialPrediction))
			.Select(s => s.Value).DefaultIfEmpty(0).Max();

	private static double Completion(OrganicPlanetViewModel planet) =>
		planet.SignalCount <= 0 ? 0 : (double)planet.CompletedCount / planet.SignalCount;
}
