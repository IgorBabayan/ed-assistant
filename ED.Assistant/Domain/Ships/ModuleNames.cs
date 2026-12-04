using System.Globalization;
using System.Text.RegularExpressions;

namespace ED.Assistant.Domain.Ships;

/// <summary>Where a module sits on the ship; the order the ship page lists them in.</summary>
public enum ModuleGroup
{
	Core,
	Optional,
	Hardpoints,
	Utility
}

/// <summary>A module symbol made readable.</summary>
/// <param name="Name">"Frame Shift Drive", "Pulse Laser".</param>
/// <param name="Rating">"5A"; empty for weapons and modules without one.</param>
/// <param name="Mount">"Gimballed · Medium" for weapons; empty otherwise.</param>
public readonly record struct ModuleName(string Name, string Rating, string Mount);

/// <summary>
/// Turns the Loadout event's symbols into what the outfitting screen shows:
/// "int_hyperdrive_size5_class5" → 5A Frame Shift Drive, "hpt_pulselaser_gimbal_medium" →
/// Pulse Laser (Gimballed · Medium), "Slot03_Size5" → optional internal of size 5. Symbols not in
/// the table are made readable from the symbol itself, so a new module still shows up.
/// </summary>
public static partial class ModuleNames
{
	private static readonly Dictionary<string, string> Internals = new(StringComparer.OrdinalIgnoreCase)
	{
		["hyperdrive"] = "Frame Shift Drive",
		["hyperdrive_overcharge"] = "Frame Shift Drive (SCO)",
		["engine"] = "Thrusters",
		["engine_fast"] = "Enhanced Performance Thrusters",
		["powerplant"] = "Power Plant",
		["powerdistributor"] = "Power Distributor",
		["lifesupport"] = "Life Support",
		["sensors"] = "Sensors",
		["fueltank"] = "Fuel Tank",
		["shieldgenerator"] = "Shield Generator",
		["shieldgenerator_strong"] = "Prismatic Shield Generator",
		["shieldgenerator_fast"] = "Bi-Weave Shield Generator",
		["fuelscoop"] = "Fuel Scoop",
		["cargorack"] = "Cargo Rack",
		["corrosionproofcargorack"] = "Corrosion Resistant Cargo Rack",
		["refinery"] = "Refinery",
		["repairer"] = "Auto Field-Maintenance Unit",
		["shieldcellbank"] = "Shield Cell Bank",
		["hullreinforcement"] = "Hull Reinforcement Package",
		["modulereinforcement"] = "Module Reinforcement Package",
		["metaalloyhullreinforcement"] = "Meta Alloy Hull Reinforcement",
		["guardianhullreinforcement"] = "Guardian Hull Reinforcement",
		["guardianmodulereinforcement"] = "Guardian Module Reinforcement",
		["guardianshieldreinforcement"] = "Guardian Shield Reinforcement",
		["guardianfsdbooster"] = "Guardian FSD Booster",
		["guardianpowerplant"] = "Guardian Hybrid Power Plant",
		["guardianpowerdistributor"] = "Guardian Hybrid Power Distributor",
		["passengercabin"] = "Passenger Cabin",
		["fighterbay"] = "Fighter Hangar",
		["buggybay"] = "Planetary Vehicle Hangar",
		["dronecontrol_collection"] = "Collector Limpet Controller",
		["dronecontrol_prospector"] = "Prospector Limpet Controller",
		["dronecontrol_fueltransfer"] = "Fuel Transfer Limpet Controller",
		["dronecontrol_repair"] = "Repair Limpet Controller",
		["dronecontrol_resourcesiphon"] = "Hatch Breaker Limpet Controller",
		["dronecontrol_recon"] = "Recon Limpet Controller",
		["dronecontrol_decontamination"] = "Decontamination Limpet Controller",
		["dronecontrol_unkvesselresearch"] = "Research Limpet Controller",
		["multidronecontrol_mining"] = "Mining Multi Limpet Controller",
		["multidronecontrol_xeno"] = "Xeno Multi Limpet Controller",
		["multidronecontrol_operations"] = "Operations Multi Limpet Controller",
		["multidronecontrol_rescue"] = "Rescue Multi Limpet Controller",
		["multidronecontrol_universal"] = "Universal Multi Limpet Controller",
		["detailedsurfacescanner"] = "Detailed Surface Scanner",
		["dockingcomputer_standard"] = "Standard Docking Computer",
		["dockingcomputer_advanced"] = "Advanced Docking Computer",
		["supercruiseassist"] = "Supercruise Assist",
		["fsdinterdictor"] = "FSD Interdictor",
		["expmodulestabiliser"] = "Experimental Weapon Stabiliser",
		["mkiimodulestabiliser"] = "Experimental Weapon Stabiliser"
	};

	private static readonly Dictionary<string, string> Hardpoints = new(StringComparer.OrdinalIgnoreCase)
	{
		["pulselaser"] = "Pulse Laser",
		["pulselaserburst"] = "Burst Laser",
		["beamlaser"] = "Beam Laser",
		["multicannon"] = "Multi-Cannon",
		["cannon"] = "Cannon",
		["slugshot"] = "Fragment Cannon",
		["railgun"] = "Rail Gun",
		["plasmaaccelerator"] = "Plasma Accelerator",
		["dumbfiremissilerack"] = "Missile Rack",
		["basicmissilerack"] = "Seeker Missile Rack",
		["advancedtorppylon"] = "Torpedo Pylon",
		["minelauncher"] = "Mine Launcher",
		["flakmortar"] = "Remote Release Flak Launcher",
		["flechettelauncher"] = "Remote Release Flechette Launcher",
		["causticmissile"] = "Enzyme Missile Rack",
		["atdumbfiremissile"] = "AX Missile Rack",
		["atmulticannon"] = "AX Multi-Cannon",
		["atventdisruptorpylon"] = "Guardian Nanite Torpedo Pylon",
		["guardian_gausscannon"] = "Guardian Gauss Cannon",
		["guardian_plasmalauncher"] = "Guardian Plasma Charger",
		["guardian_shardcannon"] = "Guardian Shard Cannon",
		["mininglaser"] = "Mining Laser",
		["mining_abrblstr"] = "Abrasion Blaster",
		["mining_seismchrgwarhd"] = "Seismic Charge Launcher",
		["mining_subsurfdispmisle"] = "Sub-Surface Displacement Missile",
		["shieldbooster"] = "Shield Booster",
		["heatsinklauncher"] = "Heat Sink Launcher",
		["chafflauncher"] = "Chaff Launcher",
		["plasmapointdefence"] = "Point Defence",
		["electroniccountermeasure"] = "Electronic Countermeasure",
		["cloudscanner"] = "Frame Shift Wake Scanner",
		["cargoscanner"] = "Manifest Scanner",
		["crimescanner"] = "Kill Warrant Scanner",
		["mrascanner"] = "Pulse Wave Analyser",
		["xenoscanner"] = "Xeno Scanner",
		["antiunknownshutdown"] = "Shutdown Field Neutraliser",
		["causticsinklauncher"] = "Caustic Sink Launcher"
	};

	private static readonly Dictionary<string, string> Armours = new(StringComparer.OrdinalIgnoreCase)
	{
		["grade1"] = "Lightweight Alloy",
		["grade2"] = "Reinforced Alloy",
		["grade3"] = "Military Grade Composite",
		["mirrored"] = "Mirrored Surface Composite",
		["reactive"] = "Reactive Surface Composite"
	};

	private static readonly string[] CoreSlots =
		["Armour", "PowerPlant", "MainEngines", "FrameShiftDrive", "LifeSupport", "PowerDistributor", "Radar", "FuelTank"];

	private static readonly string[] HardpointSizes = ["Huge", "Large", "Medium", "Small"];

	[GeneratedRegex(@"_size(\d+)(?:_class(\d+))?", RegexOptions.CultureInvariant)]
	private static partial Regex SizeClass();

	[GeneratedRegex(@"^Slot(\d+)_Size(\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
	private static partial Regex OptionalSlot();

	[GeneratedRegex(@"(\d+)$", RegexOptions.CultureInvariant)]
	private static partial Regex TrailingNumber();

	/// <summary>The readable name of a module symbol.</summary>
	public static ModuleName Describe(string? item)
	{
		if (string.IsNullOrWhiteSpace(item))
			return new ModuleName("Empty", string.Empty, string.Empty);

		var symbol = item.Trim().ToLowerInvariant();

		var armour = symbol.IndexOf("_armour_", StringComparison.Ordinal);
		if (armour >= 0)
		{
			var grade = symbol[(armour + "_armour_".Length)..];
			return new ModuleName(Armours.TryGetValue(grade, out var name) ? name : Readable(grade) + " Armour",
				string.Empty, string.Empty);
		}

		if (symbol.StartsWith("int_", StringComparison.Ordinal))
			return Rated(symbol[4..], Internals);

		if (symbol.StartsWith("hpt_", StringComparison.Ordinal))
			return Hardpoint(symbol[4..]);

		return new ModuleName(Readable(symbol), string.Empty, string.Empty);
	}

	/// <summary>Core, optional, hardpoint or utility; null for cosmetics and fixed internals the page skips.</summary>
	public static ModuleGroup? GroupOf(string? slot)
	{
		if (string.IsNullOrWhiteSpace(slot))
			return null;
		if (CoreSlots.Contains(slot, StringComparer.OrdinalIgnoreCase))
			return ModuleGroup.Core;
		if (slot.StartsWith("TinyHardpoint", StringComparison.OrdinalIgnoreCase))
			return ModuleGroup.Utility;
		if (slot.Contains("Hardpoint", StringComparison.OrdinalIgnoreCase))
			return ModuleGroup.Hardpoints;
		if (slot.StartsWith("Slot", StringComparison.OrdinalIgnoreCase) ||
		    slot.StartsWith("Military", StringComparison.OrdinalIgnoreCase))
			return ModuleGroup.Optional;
		return null;
	}

	/// <summary>"Size 5", "Military", "Large", "Utility"; empty for core slots (the name says it).</summary>
	public static string SlotLabel(string slot)
	{
		if (OptionalSlot().Match(slot) is { Success: true } optional)
			return $"Size {optional.Groups[2].Value}";
		if (slot.StartsWith("Military", StringComparison.OrdinalIgnoreCase))
			return "Military";
		if (slot.StartsWith("TinyHardpoint", StringComparison.OrdinalIgnoreCase))
			return "Utility";
		foreach (var size in HardpointSizes)
		{
			if (slot.StartsWith(size + "Hardpoint", StringComparison.OrdinalIgnoreCase))
				return size;
		}
		return string.Empty;
	}

	/// <summary>Sort key inside a group: core slots in outfitting order, hardpoints largest first, then by number.</summary>
	public static int SlotOrder(string slot)
	{
		var core = Array.FindIndex(CoreSlots, s => string.Equals(s, slot, StringComparison.OrdinalIgnoreCase));
		if (core >= 0)
			return core;

		if (OptionalSlot().Match(slot) is { Success: true } optional)
			return int.Parse(optional.Groups[1].Value, CultureInfo.InvariantCulture);

		var number = TrailingNumber().Match(slot) is { Success: true } match
			? int.Parse(match.Value, CultureInfo.InvariantCulture)
			: 0;
		for (var i = 0; i < HardpointSizes.Length; i++)
		{
			if (slot.StartsWith(HardpointSizes[i] + "Hardpoint", StringComparison.OrdinalIgnoreCase))
				return i * 100 + number;
		}
		// Military slots after the numbered ones
		return slot.StartsWith("Military", StringComparison.OrdinalIgnoreCase) ? 1000 + number : number;
	}

	private static ModuleName Hardpoint(string symbol)
	{
		// Utilities with a rating: "shieldbooster_size0_class5"
		if (SizeClass().IsMatch(symbol))
			return Rated(symbol, Hardpoints);

		var mount = string.Empty;
		var size = string.Empty;
		var utility = false;
		var words = new List<string>();
		foreach (var token in symbol.Split('_', StringSplitOptions.RemoveEmptyEntries))
		{
			switch (token)
			{
				case "fixed": mount = "Fixed"; break;
				case "gimbal": mount = "Gimballed"; break;
				case "turret": mount = "Turreted"; break;
				case "tiny": utility = true; break;
				case "small" or "medium" or "large" or "huge": size = Readable(token); break;
				default: words.Add(token); break;
			}
		}

		var (name, _) = Lookup(words, Hardpoints);
		// A utility's mount is not a choice: "Heat Sink Launcher", not "Turreted"
		if (utility)
			mount = string.Empty;
		var details = string.Join(" · ", new[] { mount, size }.Where(s => s.Length > 0));
		return new ModuleName(name, string.Empty, details);
	}

	private static ModuleName Rated(string symbol, Dictionary<string, string> names)
	{
		var rating = string.Empty;
		var words = symbol;
		var variant = string.Empty;

		if (SizeClass().Match(symbol) is { Success: true } match)
		{
			var size = match.Groups[1].Value;
			var grade = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
			rating = grade is >= 1 and <= 5 ? size + "EDCBA"[grade - 1] : size;
			words = symbol[..match.Index];
			variant = symbol[(match.Index + match.Length)..].Trim('_');
		}

		// "shieldgenerator" + "strong" = prismatic, "engine" + "fast" = enhanced performance
		if (variant.Length > 0 && names.TryGetValue(words + "_" + variant, out var special))
			return new ModuleName(special, rating, string.Empty);

		var (name, _) = Lookup(words.Split('_', StringSplitOptions.RemoveEmptyEntries), names);
		return new ModuleName(name, rating, string.Empty);
	}

	/// <summary>The longest known name the words start with ("dockingcomputer_advanced" before "dockingcomputer").</summary>
	private static (string Name, int Used) Lookup(IReadOnlyList<string> words, Dictionary<string, string> names)
	{
		for (var count = words.Count; count > 0; count--)
		{
			if (names.TryGetValue(string.Join('_', words.Take(count)), out var name))
				return (name, count);
		}
		return (words.Count == 0 ? "Unknown module" : Readable(string.Join(' ', words)), words.Count);
	}

	private static string Readable(string text) =>
		CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Replace('_', ' ').Trim());
}
