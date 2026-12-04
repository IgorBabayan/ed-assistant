using System.Globalization;

namespace ED.Assistant.Domain.Ships;

/// <summary>
/// Readable ship types: the Loadout event only has the game's symbol ("krait_mkii"). Symbols the
/// table doesn't know yet (a ship newer than the app) are made readable from the symbol itself.
/// </summary>
public static class ShipNames
{
	private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
	{
		["adder"] = "Adder",
		["anaconda"] = "Anaconda",
		["asp"] = "Asp Explorer",
		["asp_scout"] = "Asp Scout",
		["belugaliner"] = "Beluga Liner",
		["cobramkiii"] = "Cobra Mk III",
		["cobramkiv"] = "Cobra Mk IV",
		["cobramkv"] = "Cobra Mk V",
		["corsair"] = "Corsair",
		["cutter"] = "Imperial Cutter",
		["diamondback"] = "Diamondback Scout",
		["diamondbackxl"] = "Diamondback Explorer",
		["dolphin"] = "Dolphin",
		["eagle"] = "Eagle",
		["empire_courier"] = "Imperial Courier",
		["empire_eagle"] = "Imperial Eagle",
		["empire_trader"] = "Imperial Clipper",
		["explorer_nx"] = "Caspian Explorer",
		["federation_corvette"] = "Federal Corvette",
		["federation_dropship"] = "Federal Dropship",
		["federation_dropship_mkii"] = "Federal Assault Ship",
		["federation_gunship"] = "Federal Gunship",
		["ferdelance"] = "Fer-de-Lance",
		["hauler"] = "Hauler",
		["independant_trader"] = "Keelback",
		["krait_light"] = "Krait Phantom",
		["krait_mkii"] = "Krait Mk II",
		["lakonminer"] = "Type-11 Prospector",
		["mamba"] = "Mamba",
		["mandalay"] = "Mandalay",
		["orca"] = "Orca",
		["panthermkii"] = "Panther Clipper Mk II",
		["python"] = "Python",
		["python_nx"] = "Python Mk II",
		["sidewinder"] = "Sidewinder",
		["type6"] = "Type-6 Transporter",
		["type7"] = "Type-7 Transporter",
		["type8"] = "Type-8 Transporter",
		["type9"] = "Type-9 Heavy",
		["type9_military"] = "Type-10 Defender",
		["typex"] = "Alliance Chieftain",
		["typex_2"] = "Alliance Crusader",
		["typex_3"] = "Alliance Challenger",
		["viper"] = "Viper Mk III",
		["viper_mkiv"] = "Viper Mk IV",
		["vulture"] = "Vulture"
	};

	/// <summary>"Krait Mk II"; the game's own localised name wins when the journal has one.</summary>
	public static string Display(string? symbol, string? localised = null)
	{
		if (!string.IsNullOrWhiteSpace(localised))
			return localised.Trim();
		if (string.IsNullOrWhiteSpace(symbol))
			return "Unknown ship";

		return Names.TryGetValue(symbol.Trim(), out var name) ? name : Readable(symbol);
	}

	/// <summary>"some_new_ship" → "Some New Ship".</summary>
	internal static string Readable(string symbol) =>
		CultureInfo.InvariantCulture.TextInfo.ToTitleCase(symbol.Trim().Replace('_', ' ').ToLowerInvariant());
}
