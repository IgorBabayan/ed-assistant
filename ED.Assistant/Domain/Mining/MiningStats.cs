using System.Globalization;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Mining;

/// <summary>One material of a prospected asteroid.</summary>
/// <param name="Symbol">"platinum".</param>
/// <param name="Name">"Platinum".</param>
/// <param name="Percent">0…100.</param>
/// <param name="IsValuable">Worth announcing: see <see cref="MiningMaterials.IsValuable"/>.</param>
public readonly record struct ProspectMaterial(string Symbol, string Name, double Percent, bool IsValuable);

/// <summary>What the last prospector limpet found.</summary>
/// <param name="Materials">Highest proportion first.</param>
/// <param name="Content">"High", "Medium", "Low".</param>
/// <param name="Remaining">Percent left to mine, 0…100.</param>
/// <param name="Motherlode">The core's material, or null when the asteroid has none.</param>
public sealed record Prospect(
	DateTime Time,
	IReadOnlyList<ProspectMaterial> Materials,
	string Content,
	double Remaining,
	string? Motherlode)
{
	public bool HasMotherlode => !string.IsNullOrWhiteSpace(Motherlode);

	/// <summary>The valuable material with the highest proportion, if any.</summary>
	public ProspectMaterial? BestValuable => Materials.Where(m => m.IsValuable).Select(m => (ProspectMaterial?)m).FirstOrDefault();

	/// <summary>Worth saying out loud: a motherlode, or a valuable material at <see cref="MiningMaterials.AlertPercent"/> or more.</summary>
	public bool IsWorthAnnouncing => HasMotherlode || BestValuable is { Percent: >= MiningMaterials.AlertPercent };

	public static Prospect From(ProspectedAsteroidEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var materials = (e.Materials ?? [])
			.Where(m => !string.IsNullOrWhiteSpace(m.Name))
			.Select(m => new ProspectMaterial(
				m.Name.Trim().ToLowerInvariant(),
				MiningMaterials.Display(m.Name, m.NameLocalised),
				Math.Clamp(m.Proportion, 0, 100),
				MiningMaterials.IsValuable(m.Name)))
			.OrderByDescending(m => m.Percent)
			.ToArray();

		var motherlode = string.IsNullOrWhiteSpace(e.MotherlodeMaterial)
			? null
			: MiningMaterials.Display(e.MotherlodeMaterial, e.MotherlodeMaterialLocalised);

		return new Prospect(e.Timestamp, materials, ContentOf(e), Math.Clamp(e.Remaining, 0, 100), motherlode);
	}

	/// <summary>"$AsteroidMaterialContent_High;" → "High".</summary>
	private static string ContentOf(ProspectedAsteroidEvent e)
	{
		var content = e.Content ?? string.Empty;
		foreach (var level in new[] { "High", "Medium", "Low" })
		{
			if (content.Contains(level, StringComparison.OrdinalIgnoreCase))
				return level;
		}

		var localised = e.ContentLocalised ?? string.Empty;
		var colon = localised.LastIndexOf(':');
		return (colon >= 0 ? localised[(colon + 1)..] : localised).Trim();
	}
}

/// <summary>
/// The commander's mining since the last game login. Immutable: each change makes a new record,
/// so journal state snapshots share it without copying.
/// </summary>
public sealed record MiningStats
{
	// Before Empty: static fields are set in the order they're written, and Empty's Refined reads it
	private static readonly IReadOnlyDictionary<string, int> NoTons = new Dictionary<string, int>();

	public static MiningStats Empty { get; } = new();

	/// <summary>Tons per hour are shown only after this long: a few minutes say nothing.</summary>
	public static readonly TimeSpan MinimumForRate = TimeSpan.FromMinutes(5);

	/// <summary>The first prospect or refined ton (UTC); null before any.</summary>
	public DateTime? Start { get; init; }

	/// <summary>The last mining event (UTC).</summary>
	public DateTime? LastActivity { get; init; }

	public int Prospected { get; init; }
	public int Motherlodes { get; init; }
	public int Cracked { get; init; }
	public int ProspectorsLaunched { get; init; }
	public int CollectorsLaunched { get; init; }

	/// <summary>Tons refined by material name ("Platinum").</summary>
	public IReadOnlyDictionary<string, int> Refined { get; init; } = NoTons;

	public int RefinedTotal { get; init; }

	public Prospect? LastProspect { get; init; }

	/// <summary>Limpets in the hold; null until a cargo list said.</summary>
	public int? Limpets { get; init; }

	public bool HasActivity => Start is not null;

	public MiningStats WithProspect(Prospect prospect) => Touch(prospect.Time) with
	{
		Prospected = Prospected + 1,
		Motherlodes = prospect.HasMotherlode ? Motherlodes + 1 : Motherlodes,
		LastProspect = prospect
	};

	public MiningStats WithRefined(DateTime time, string material)
	{
		var refined = new Dictionary<string, int>(Refined, StringComparer.OrdinalIgnoreCase);
		refined[material] = refined.GetValueOrDefault(material) + 1;
		return Touch(time) with { Refined = refined, RefinedTotal = RefinedTotal + 1 };
	}

	public MiningStats WithCracked(DateTime time) => Touch(time) with { Cracked = Cracked + 1 };

	/// <summary>A limpet left the hold; prospectors and collectors are counted.</summary>
	public MiningStats WithLaunch(string type)
	{
		var stats = this with { Limpets = Limpets is { } count ? Math.Max(0, count - 1) : null };
		if (string.Equals(type, "Prospector", StringComparison.OrdinalIgnoreCase))
			return stats with { ProspectorsLaunched = ProspectorsLaunched + 1 };
		if (string.Equals(type, "Collection", StringComparison.OrdinalIgnoreCase))
			return stats with { CollectorsLaunched = CollectorsLaunched + 1 };
		return stats;
	}

	/// <summary>Limpets bought (positive) or sold / ejected (negative); unknown counts stay unknown.</summary>
	public MiningStats WithLimpetChange(int delta) =>
		Limpets is { } count && delta != 0 ? this with { Limpets = Math.Max(0, count + delta) } : this;

	public MiningStats WithLimpets(int count) => Limpets == count ? this : this with { Limpets = Math.Max(0, count) };

	/// <summary>A new login: counters start again, the limpets in the hold are still there.</summary>
	public MiningStats Restart() => HasActivity ? Empty with { Limpets = Limpets } : this;

	/// <summary>Tons refined per hour from the first mining event to <paramref name="now"/>; null in the first minutes.</summary>
	public double? TonsPerHour(DateTime now)
	{
		if (Start is not { } start || RefinedTotal == 0)
			return null;

		var duration = now - start;
		return duration < MinimumForRate ? null : RefinedTotal / duration.TotalHours;
	}

	/// <summary>Materials refined, most tons first.</summary>
	public IReadOnlyList<KeyValuePair<string, int>> RefinedByTons() =>
		[.. Refined.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)];

	private MiningStats Touch(DateTime time) => this with { Start = Start ?? time, LastActivity = time };
}

/// <summary>Names and value of the minable materials.</summary>
public static class MiningMaterials
{
	/// <summary>A valuable material at this percent or more is announced.</summary>
	public const double AlertPercent = 15;

	// The materials miners go out for; prospecting the rest is not worth a voice line
	private static readonly HashSet<string> Valuable = new(StringComparer.OrdinalIgnoreCase)
	{
		"alexandrite", "benitoite", "bromellite", "gold", "grandidierite", "lowtemperaturediamond",
		"monazite", "musgravite", "opal", "osmium", "painite", "palladium", "platinum", "praseodymium",
		"rhodplumsite", "samarium", "serendibite", "silver", "tritium"
	};

	private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
	{
		["lowtemperaturediamond"] = "Low Temperature Diamonds",
		["opal"] = "Void Opals",
		["methanolmonohydratecrystals"] = "Methanol Monohydrate Crystals",
		["methaneclathrate"] = "Methane Clathrate",
		["lithiumhydroxide"] = "Lithium Hydroxide",
		["liquidoxygen"] = "Liquid Oxygen",
		["hydrogenperoxide"] = "Hydrogen Peroxide"
	};

	/// <summary>"$platinum_name;", "platinum" or "Platinum" → is it worth announcing.</summary>
	public static bool IsValuable(string? symbol) => !string.IsNullOrWhiteSpace(symbol) && Valuable.Contains(Symbol(symbol));

	/// <summary>The game's localised name when there is one, otherwise a readable symbol.</summary>
	public static string Display(string? symbol, string? localised = null)
	{
		if (!string.IsNullOrWhiteSpace(localised))
			return localised.Trim();
		if (string.IsNullOrWhiteSpace(symbol))
			return "Unknown";

		var key = Symbol(symbol);
		return Names.TryGetValue(key, out var name)
			? name
			: CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key);
	}

	/// <summary>"$painite_name;" → "painite".</summary>
	internal static string Symbol(string symbol)
	{
		var key = symbol.Trim();
		if (key.StartsWith('$'))
			key = key[1..];
		if (key.EndsWith("_name;", StringComparison.OrdinalIgnoreCase))
			key = key[..^"_name;".Length];
		return key.TrimEnd(';').ToLowerInvariant();
	}
}
