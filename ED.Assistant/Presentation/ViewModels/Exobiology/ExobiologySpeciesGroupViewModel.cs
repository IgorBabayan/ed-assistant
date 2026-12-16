using System.Globalization;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.ViewModels.System;

namespace ED.Assistant.Presentation.ViewModels.Exobiology;

/// <summary>
/// Two or more species of one genus on a planet card, under one row: "Stratum", "2 species", with the range
/// of their values instead of a price. Opens to the species rows.
/// </summary>
public sealed partial class ExobiologySpeciesGroupViewModel : ObservableObject
{
	public ExobiologySpeciesGroupViewModel(string key, IReadOnlyList<OrganicSignalViewModel> species)
	{
		Key = key;
		Species = species;
		Name = NameOf(species);
		IsExcluded = species.All(s => s.IsExcluded);

		// Excluded species are no longer possible: they only count when there is nothing else
		decimal min = 0, max = 0;
		var distances = new List<string>(1);
		foreach (var s in species)
		{
			if (s.IsExcluded && !IsExcluded)
				continue;

			if (s.Distance != "—" && !distances.Contains(s.Distance))
				distances.Add(s.Distance);

			if (s.Value <= 0)
				continue;

			min = min == 0 ? s.Value : Math.Min(min, s.Value);
			max = Math.Max(max, s.Value);
		}

		MinValue = min;
		MaxValue = max;
		ValueText = max <= 0 ? "—" : min == max ? max.ToMillions() : $"{min.ToMillions()} - {max.ToMillions()}";
		Distance = distances.Count == 0 ? "—" : string.Join(" / ", distances);
	}

	/// <summary>Identifies the group in its section across rebuilds: the genus.</summary>
	public string Key { get; }

	public string Name { get; }

	public IReadOnlyList<OrganicSignalViewModel> Species { get; }

	public string CountText => Species.Count.ToString(CultureInfo.InvariantCulture) + " species";

	public decimal MinValue { get; }

	public decimal MaxValue { get; }

	/// <summary>"16.2 M - 19.01 M"; one value when they are all worth the same.</summary>
	public string ValueText { get; }

	public string Distance { get; }

	/// <summary>Every species of the group is excluded.</summary>
	public bool IsExcluded { get; }

	/// <summary>Value colour of the most valuable species, with the limits of the species rows.</summary>
	public bool IsMediumValue => !IsExcluded && MaxValue is >= 5_000_000 and <= 10_000_000;

	public bool IsHighValue => !IsExcluded && MaxValue > 10_000_000;

	/// <summary>The species are shown. Groups start closed; the page remembers the ones opened.</summary>
	[ObservableProperty]
	public partial bool IsExpanded { get; set; }

	/// <summary>
	/// A section's rows in their own order: species alone in their genus as they are, the others as one group
	/// at the place of the first.
	/// </summary>
	internal static IReadOnlyList<object> Rows(IReadOnlyList<OrganicSignalViewModel> species)
	{
		if (species.Count < 2)
			return species;

		var byGenus = new Dictionary<string, List<OrganicSignalViewModel>>(species.Count, StringComparer.OrdinalIgnoreCase);
		foreach (var s in species)
		{
			var key = KeyOf(s);
			if (key.Length == 0)
				continue;

			if (byGenus.TryGetValue(key, out var same))
				same.Add(s);
			else
				byGenus.Add(key, [s]);
		}

		var rows = new List<object>(species.Count);
		foreach (var s in species)
		{
			var key = KeyOf(s);
			if (key.Length == 0 || byGenus[key] is not { Count: > 1 } same)
				rows.Add(s);
			else if (ReferenceEquals(same[0], s))
				rows.Add(new ExobiologySpeciesGroupViewModel(key, same));
		}

		return rows;
	}

	// The genus id first: "Roseum Anemone" and "Roseum Brain Tree" share their first word, not their genus
	private static string KeyOf(OrganicSignalViewModel s) =>
		!string.IsNullOrWhiteSpace(s.GenusId) ? s.GenusId : s.BiologyType;

	/// <summary>
	/// What the names share: "Stratum" of "Stratum Tectonicas" and "Stratum Paleas", but "Brain Tree" of
	/// "Roseum Brain Tree" and "Viride Brain Tree", where the genus comes last.
	/// </summary>
	private static string NameOf(IReadOnlyList<OrganicSignalViewModel> species)
	{
		var first = species[0].Name.Split(' ');
		var shared = first.Length - 1;
		var differ = false;

		for (var i = 1; i < species.Count; i++)
		{
			if (string.Equals(species[i].Name, species[0].Name, StringComparison.OrdinalIgnoreCase))
				continue;

			differ = true;
			var words = species[i].Name.Split(' ');
			var same = 0;
			while (same < shared && same < words.Length - 1 &&
			       string.Equals(first[^(same + 1)], words[^(same + 1)], StringComparison.OrdinalIgnoreCase))
				same++;
			shared = same;
		}

		return differ && shared > 0 ? string.Join(' ', first[^shared..]) : species[0].Genus;
	}
}
