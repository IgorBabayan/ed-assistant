using System.Globalization;

namespace ED.Assistant.Domain.Odyssey;

/// <summary>
/// English names of suits, weapons and their modifications from the journal's symbols, so
/// upgrade costs are found whatever language the game is played in.
/// </summary>
public static class GearNames
{
	private static readonly Dictionary<string, string> Suits = new(StringComparer.OrdinalIgnoreCase)
	{
		["utilitysuit"] = "Maverick",
		["tacticalsuit"] = "Dominator",
		["explorationsuit"] = "Artemis",
		["flightsuit"] = "Flight Suit"
	};

	private static readonly Dictionary<string, string> Weapons = new(StringComparer.OrdinalIgnoreCase)
	{
		["wpn_m_assaultrifle_kinetic_fauto"] = "Karma AR-50",
		["wpn_m_submachinegun_kinetic_fauto"] = "Karma C-44",
		["wpn_s_pistol_kinetic_sauto"] = "Karma P-15",
		["wpn_m_launcher_rocket_sauto"] = "Karma L-6",
		["wpn_m_assaultrifle_plasma_fauto"] = "Manticore Oppressor",
		["wpn_m_shotgun_plasma_doublebarrel"] = "Manticore Intimidator",
		["wpn_m_sniper_plasma_charged"] = "Manticore Executioner",
		["wpn_s_pistol_plasma_charged"] = "Manticore Tormentor",
		["wpn_m_assaultrifle_laser_fauto"] = "TK Aphelion",
		["wpn_m_submachinegun_laser_fauto"] = "TK Eclipse",
		["wpn_s_pistol_laser_sauto"] = "TK Zenith"
	};

	private static readonly Dictionary<string, string> Mods = new(StringComparer.OrdinalIgnoreCase)
	{
		["suit_backpackcapacity"] = "Extra backpack capacity",
		["suit_batterycapacity"] = "Improved battery capacity",
		["suit_increasedammoreserves"] = "Extra ammo capacity",
		["suit_improvedarmouring"] = "Damage resistance",
		["suit_improvedjumpassist"] = "Improved jump assist",
		["suit_reducedtoolbatteryconsumption"] = "Reduced tool battery consumption",
		["suit_increasedo2capacity"] = "Increased air reserves",
		["suit_increasedsprintduration"] = "Increased sprint duration",
		["suit_increasedshieldregen"] = "Faster shield regen",
		["suit_improvedradar"] = "Enhanced tracking",
		["suit_nightvision"] = "Night vision",
		["suit_quieterfootsteps"] = "Quieter footsteps",
		["suit_increasedmeleedamage"] = "Added melee damage",
		["suit_combatmovementspeed"] = "Combat movement speed",
		["weapon_accuracy"] = "Higher accuracy",
		["weapon_clipsize"] = "Magazine size",
		["weapon_handling"] = "Faster handling",
		["weapon_headshotdamage"] = "Headshot damage",
		["weapon_hipfireaccuracy"] = "Improved hip fire accuracy",
		["weapon_range"] = "Greater range",
		["weapon_reloadspeed"] = "Reload speed",
		["weapon_scope"] = "Scope",
		["weapon_stability"] = "Stability",
		["weapon_stowedreloading"] = "Stowed reloading",
		["weapon_suppression_pressurised"] = "Noise suppressor",
		["weapon_suppression_unpressurised"] = "Audio masking"
	};

	/// <summary>"utilitysuit_class3" → ("Maverick", 3); a symbol without a class is grade 1.</summary>
	public static (string Name, int Class) Suit(string symbol, string? localised = null)
	{
		var (stem, grade) = SplitClass(symbol);
		var name = Suits.TryGetValue(stem, out var known)
			? known
			: !string.IsNullOrWhiteSpace(localised) ? localised.Replace(" Suit", string.Empty, StringComparison.Ordinal).Trim() : stem;
		return (name, grade);
	}

	/// <summary>"wpn_m_assaultrifle_kinetic_fauto" → "Karma AR-50"; the game's own name for one this table lacks.</summary>
	public static string Weapon(string symbol, string? localised = null) =>
		Weapons.TryGetValue(symbol, out var known)
			? known
			: !string.IsNullOrWhiteSpace(localised) ? localised.Trim() : symbol;

	/// <summary>"weapon_stability" → "Stability"; an unknown one in words ("suit_newthing" → "Newthing").</summary>
	public static string Mod(string symbol)
	{
		if (Mods.TryGetValue(symbol, out var known))
			return known;
		var words = symbol;
		foreach (var prefix in new[] { "suit_", "weapon_" })
		{
			if (words.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				words = words[prefix.Length..];
		}
		words = words.Replace('_', ' ').Trim();
		return words.Length == 0 ? symbol : char.ToUpperInvariant(words[0]) + words[1..];
	}

	/// <summary>"Primary 1", "Primary 2", "Secondary" from the journal's slot names.</summary>
	public static string Slot(string? slot) => slot switch
	{
		"PrimaryWeapon1" => "Primary 1",
		"PrimaryWeapon2" => "Primary 2",
		"SecondaryWeapon" => "Secondary",
		null or "" => string.Empty,
		_ => slot
	};

	private static (string Stem, int Class) SplitClass(string symbol)
	{
		var at = symbol.LastIndexOf("_class", StringComparison.OrdinalIgnoreCase);
		if (at > 0 && int.TryParse(symbol.AsSpan(at + 6), NumberStyles.None, CultureInfo.InvariantCulture, out var grade))
			return (symbol[..at], Math.Clamp(grade, 1, OdysseyCatalog.MaxGrade));
		return (symbol, 1);
	}
}
