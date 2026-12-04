using System.Globalization;
using ED.Assistant.Domain.Mining;

namespace ED.Assistant.Presentation.Helpers.Mining;

/// <summary>One material of the last prospect: "Platinum 32%".</summary>
public sealed record ProspectRow(string Name, double Percent, string PercentText, bool IsValuable);

/// <summary>One refined material: "Painite 34 t".</summary>
public sealed record RefinedRow(string Name, int Tons, string TonsText, double Share);

/// <summary>Ready-to-bind texts of the mining page and the overlay block.</summary>
public sealed record MiningDisplay
{
	public static MiningDisplay Empty { get; } = new();

	public bool HasActivity { get; init; }

	/// <summary>"34 t".</summary>
	public string Refined { get; init; } = "0 t";

	/// <summary>"21.5 t/h"; "—" in the first minutes.</summary>
	public string Rate { get; init; } = "—";

	/// <summary>"40 · 2 motherlodes".</summary>
	public string Prospected { get; init; } = "0";

	/// <summary>"12", "—" when the hold wasn't listed yet.</summary>
	public string Limpets { get; init; } = "—";

	/// <summary>"38 prospectors · 52 collectors".</summary>
	public string Launched { get; init; } = string.Empty;

	/// <summary>"Motherlode: Alexandrite" or "Platinum 32%"; empty before the first prospect.</summary>
	public string LastProspectHeadline { get; init; } = string.Empty;

	/// <summary>"Content high · 100% left".</summary>
	public string LastProspectDetails { get; init; } = string.Empty;

	public bool HasProspect => LastProspectHeadline.Length > 0;

	public bool LastProspectIsGood { get; init; }

	public IReadOnlyList<ProspectRow> ProspectMaterials { get; init; } = [];

	public IReadOnlyList<RefinedRow> RefinedMaterials { get; init; } = [];

	public bool HasRefined => RefinedMaterials.Count > 0;

	public static MiningDisplay From(MiningStats stats, DateTime utcNow)
	{
		if (!stats.HasActivity && stats.Limpets is null)
			return Empty;

		var prospect = stats.LastProspect;
		var refined = stats.RefinedByTons();
		var most = refined.Count > 0 ? refined[0].Value : 0;

		return new MiningDisplay
		{
			HasActivity = stats.HasActivity,
			Refined = Tons(stats.RefinedTotal),
			Rate = stats.TonsPerHour(utcNow) is { } rate ? $"{rate.ToString("0.#", CultureInfo.InvariantCulture)} t/h" : "—",
			Prospected = stats.Motherlodes > 0
				? $"{Number(stats.Prospected)} · {Plural(stats.Motherlodes, "motherlode")}"
				: Number(stats.Prospected),
			Limpets = stats.Limpets is { } limpets ? Number(limpets) : "—",
			Launched = $"{Plural(stats.ProspectorsLaunched, "prospector")} · {Plural(stats.CollectorsLaunched, "collector")}",
			LastProspectHeadline = prospect is null ? string.Empty : Headline(prospect),
			LastProspectDetails = prospect is null ? string.Empty : Details(prospect),
			LastProspectIsGood = prospect?.IsWorthAnnouncing == true,
			ProspectMaterials = prospect is null
				? []
				: [.. prospect.Materials.Select(m => new ProspectRow(m.Name, m.Percent, Percent(m.Percent), m.IsValuable))],
			RefinedMaterials = [.. refined.Select(p => new RefinedRow(p.Key, p.Value, Tons(p.Value),
				most > 0 ? 100.0 * p.Value / most : 0))]
		};
	}

	/// <summary>"Motherlode: Alexandrite", "Platinum 32%", or the richest material.</summary>
	internal static string Headline(Prospect prospect)
	{
		if (prospect.HasMotherlode)
			return $"Motherlode: {prospect.Motherlode}";

		ProspectMaterial? best = prospect.BestValuable;
		if (best is null && prospect.Materials.Count > 0)
			best = prospect.Materials[0];
		return best is { } material ? $"{material.Name} {Percent(material.Percent)}" : "Nothing of value";
	}

	/// <summary>"Content high · 100% left".</summary>
	internal static string Details(Prospect prospect)
	{
		var content = string.IsNullOrWhiteSpace(prospect.Content) ? "Content unknown" : $"Content {prospect.Content.ToLowerInvariant()}";
		return $"{content} · {Percent(prospect.Remaining)} left";
	}

	internal static string Percent(double value) => $"{value.ToString("0.#", CultureInfo.InvariantCulture)}%";

	private static string Tons(int tons) => $"{Number(tons)} t";

	private static string Number(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);

	private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Number(count)} {noun}s";
}
