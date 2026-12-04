using System.Globalization;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Helpers.Missions;

namespace ED.Assistant.Presentation.Helpers.Ships;

/// <summary>One module row of the ship page.</summary>
/// <param name="Engineering">"Increased range · G5"; empty when not engineered.</param>
/// <param name="GradeTag">"G1"…"G5" for the grade badge's colour.</param>
/// <param name="Health">"100%".</param>
public sealed record ModuleRow(
	string Name,
	string Rating,
	string Slot,
	string Mount,
	string Engineering,
	string Experimental,
	string GradeTag,
	string Health,
	bool IsDamaged,
	bool IsOff)
{
	public bool HasRating => Rating.Length > 0;
	public bool IsEngineered => Engineering.Length > 0;
	public bool HasExperimental => Experimental.Length > 0;

	/// <summary>"Gimballed · Medium · Size 5": what is known of where and how it is fitted.</summary>
	public string Details => string.Join(" · ", new[] { Mount, Slot }.Where(s => s.Length > 0));
}

/// <summary>"Core internals (8)" and its modules.</summary>
public sealed record ModuleGroupRow(string Title, IReadOnlyList<ModuleRow> Modules)
{
	public string Header => $"{Title} ({Modules.Count.ToString(CultureInfo.InvariantCulture)})";
}

/// <summary>A stored ship.</summary>
/// <param name="Status">"In transit · 12 m", "Wanted", or empty.</param>
public sealed record FleetRow(string Name, string Type, string Location, string Value, string Status)
{
	public bool HasStatus => Status.Length > 0;
}

/// <summary>The ship page's header and tiles, ready to bind.</summary>
public sealed record ShipDisplay
{
	public static ShipDisplay Empty { get; } = new();

	public bool HasShip { get; init; }

	/// <summary>The ship's own name, or its type when it has none.</summary>
	public string Title { get; init; } = "No ship loaded";

	/// <summary>"Krait Mk II · KR-02T".</summary>
	public string Subtitle { get; init; } = "Board a ship in the game: its loadout is read from the journal.";

	public string Value { get; init; } = "—";
	public string Rebuy { get; init; } = "—";
	public string JumpRange { get; init; } = "—";
	public string Cargo { get; init; } = "—";
	public string Fuel { get; init; } = "—";
	public string Hull { get; init; } = "—";
	public string Mass { get; init; } = "—";

	/// <summary>"14 of 32 modules engineered".</summary>
	public string Engineered { get; init; } = string.Empty;

	public bool IsHullDamaged { get; init; }

	public static ShipDisplay From(ShipLoadout? ship)
	{
		if (ship is null)
			return Empty;

		var title = string.IsNullOrWhiteSpace(ship.Name) ? ship.TypeName : ship.Name;
		var subtitle = string.IsNullOrWhiteSpace(ship.Name) ? string.Empty : ship.TypeName;
		if (!string.IsNullOrWhiteSpace(ship.Ident))
			subtitle = subtitle.Length == 0 ? ship.Ident : $"{subtitle} · {ship.Ident}";

		var engineered = ship.Modules.Count(m => m.IsEngineered);
		return new ShipDisplay
		{
			HasShip = true,
			Title = title,
			Subtitle = subtitle,
			Value = MissionDisplay.Credits(ship.Value),
			Rebuy = MissionDisplay.Credits(ship.Rebuy),
			JumpRange = ship.MaxJumpRange > 0 ? $"{ship.MaxJumpRange.ToString("0.00", CultureInfo.InvariantCulture)} ly" : "—",
			Cargo = $"{ship.CargoCapacity.ToString("#,0", CultureInfo.InvariantCulture)} t",
			Fuel = ship.FuelMain > 0 ? $"{ship.FuelMain.ToString("0.#", CultureInfo.InvariantCulture)} t" : "—",
			Hull = Percent(ship.HullHealth),
			Mass = ship.UnladenMass > 0 ? $"{ship.UnladenMass.ToString("#,0.#", CultureInfo.InvariantCulture)} t" : "—",
			Engineered = $"{engineered.ToString(CultureInfo.InvariantCulture)} of {ship.Modules.Count.ToString(CultureInfo.InvariantCulture)} modules engineered",
			IsHullDamaged = ship.HullHealth < 0.999
		};
	}

	/// <summary>Core, optional, hardpoints, utility; empty groups are left out.</summary>
	public static IReadOnlyList<ModuleGroupRow> Groups(ShipLoadout? ship)
	{
		if (ship is null)
			return [];

		var groups = new List<ModuleGroupRow>(4);
		foreach (var group in ship.Modules.GroupBy(m => m.Group).OrderBy(g => g.Key))
			groups.Add(new ModuleGroupRow(GroupTitle(group.Key), [.. group.Select(Row)]));
		return groups;
	}

	/// <summary>Stored ships; the one flown is never listed.</summary>
	public static IReadOnlyList<FleetRow> Fleet(ShipFleet fleet, long? currentShipId, DateTime utcNow) =>
	[
		.. fleet.Ships
			.Where(s => s.ShipId != currentShipId)
			.Select(s => new FleetRow(
				string.IsNullOrWhiteSpace(s.Name) ? s.TypeName : s.Name,
				s.TypeName,
				Location(s),
				MissionDisplay.Credits(s.Value),
				Status(s, utcNow)))
	];

	/// <summary>"4 ships · 380 M"; "No other ships" when the shipyard listed none; empty when never listed.</summary>
	public static string FleetSummary(ShipFleet fleet, long? currentShipId)
	{
		var ships = fleet.Ships.Where(s => s.ShipId != currentShipId).ToArray();
		if (ships.Length == 0)
			return fleet.IsKnown ? "No other ships" : "Open a shipyard in the game to list your stored ships.";

		var count = ships.Length == 1 ? "1 ship" : $"{ships.Length.ToString(CultureInfo.InvariantCulture)} ships";
		var value = ships.Sum(s => s.Value);
		return value > 0 ? $"{count} · {((decimal)value).ToCompact()}" : count;
	}

	internal static ModuleRow Row(ShipModule module) => new(
		module.Name,
		module.Rating,
		// Only an optional slot's size adds something: a weapon's mount already says its size,
		// and the group heading says core or utility
		module.Group == ModuleGroup.Optional ? module.SlotLabel : string.Empty,
		module.Mount,
		module.IsEngineered
			? $"{(module.Blueprint.Length > 0 ? module.Blueprint : "Engineered")} · G{module.Grade.ToString(CultureInfo.InvariantCulture)}"
			: string.Empty,
		module.Experimental,
		module.IsEngineered ? $"G{Math.Clamp(module.Grade, 1, 5).ToString(CultureInfo.InvariantCulture)}" : string.Empty,
		Percent(module.Health),
		module.Health < 0.999,
		!module.IsOn);

	private static string GroupTitle(ModuleGroup group) => group switch
	{
		ModuleGroup.Core => "Core internals",
		ModuleGroup.Optional => "Optional internals",
		ModuleGroup.Hardpoints => "Hardpoints",
		_ => "Utility mounts"
	};

	private static string Location(FleetShip ship)
	{
		if (string.IsNullOrWhiteSpace(ship.System))
			return "Unknown location";
		return string.IsNullOrWhiteSpace(ship.Station) ? ship.System : $"{ship.System} / {ship.Station}";
	}

	private static string Status(FleetShip ship, DateTime utcNow)
	{
		if (ship.IsInTransit(utcNow))
		{
			return ship.ArrivesAt is { } arrival
				? $"In transit · {MissionDisplay.TimeLeft(arrival - utcNow)}"
				: "In transit";
		}
		return ship.Hot ? "Wanted" : string.Empty;
	}

	private static string Percent(double value) =>
		$"{Math.Round(Math.Clamp(value, 0, 1) * 100).ToString("0", CultureInfo.InvariantCulture)}%";
}
