using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Ships;

/// <summary>A ship the commander owns but isn't flying.</summary>
/// <param name="System">Where it is kept; null when the game didn't say.</param>
/// <param name="Station">The station, when known (ships at the shipyard just opened).</param>
/// <param name="ArrivesAt">A transfer under way: when it arrives (journal time, UTC).</param>
public sealed record FleetShip(
	long ShipId,
	string Type,
	string TypeName,
	string Name,
	string? System,
	string? Station,
	long Value,
	bool Hot = false,
	bool InTransit = false,
	DateTime? ArrivesAt = null)
{
	/// <summary>On its way, at <paramref name="now"/> (UTC).</summary>
	public bool IsInTransit(DateTime now) => ArrivesAt is { } arrival ? arrival > now : InTransit;
}

/// <summary>
/// The stored ships: the last StoredShips event (written when the shipyard opens) kept current by
/// the swaps, purchases, sales and transfers since. Immutable: each change makes a new fleet.
/// </summary>
public sealed class ShipFleet
{
	public static ShipFleet Empty { get; } = new([], null, null, false);

	private ShipFleet(IReadOnlyList<FleetShip> ships, string? shipyardSystem, string? shipyardStation, bool isKnown)
	{
		Ships = ships;
		ShipyardSystem = shipyardSystem;
		ShipyardStation = shipyardStation;
		IsKnown = isKnown;
	}

	/// <summary>Stored ships, sorted by system then name.</summary>
	public IReadOnlyList<FleetShip> Ships { get; }

	/// <summary>The shipyard last opened: where a swapped-out ship is left.</summary>
	public string? ShipyardSystem { get; }
	public string? ShipyardStation { get; }

	/// <summary>A StoredShips event was read: an empty list means no other ships, not "unknown".</summary>
	public bool IsKnown { get; }

	public static ShipFleet From(StoredShipsEvent stored)
	{
		ArgumentNullException.ThrowIfNull(stored);

		var ships = new List<FleetShip>();
		foreach (var ship in stored.ShipsHere ?? [])
			ships.Add(Create(ship, stored.StarSystem, stored.StationName));
		foreach (var ship in stored.ShipsRemote ?? [])
			ships.Add(Create(ship, ship.StarSystem, null));

		return new ShipFleet(Sort(ships), stored.StarSystem, stored.StationName, true);
	}

	/// <summary>
	/// A swap or a purchase that kept the old ship: <paramref name="takenOut"/> leaves the fleet,
	/// the ship flown until now (<paramref name="current"/>, when its Loadout is known) stays at the shipyard.
	/// </summary>
	public ShipFleet Store(long? storedShipId, string? storedType, long? takenOut, ShipLoadout? current)
	{
		var ships = Ships.Where(s => s.ShipId != takenOut && s.ShipId != storedShipId).ToList();

		if (storedShipId is { } id && !string.IsNullOrWhiteSpace(storedType))
		{
			var known = current?.ShipId == id ? current : null;
			ships.Add(new FleetShip(
				id,
				storedType,
				ShipNames.Display(storedType),
				known?.Name ?? string.Empty,
				ShipyardSystem,
				ShipyardStation,
				known?.Value ?? Ships.FirstOrDefault(s => s.ShipId == id)?.Value ?? 0));
		}

		return new ShipFleet(Sort(ships), ShipyardSystem, ShipyardStation, IsKnown);
	}

	/// <summary>The ship was sold.</summary>
	public ShipFleet Remove(long? shipId) =>
		shipId is { } id && Ships.Any(s => s.ShipId == id)
			? new ShipFleet(Sort(Ships.Where(s => s.ShipId != id).ToList()), ShipyardSystem, ShipyardStation, IsKnown)
			: this;

	/// <summary>The ship was sent for: it arrives at the shipyard last opened after <paramref name="seconds"/>.</summary>
	public ShipFleet Transfer(long? shipId, DateTime requested, long? seconds)
	{
		if (shipId is not { } id || Ships.FirstOrDefault(s => s.ShipId == id) is not { } ship)
			return this;

		var moved = ship with
		{
			System = ShipyardSystem,
			Station = ShipyardStation,
			InTransit = true,
			ArrivesAt = requested.AddSeconds(Math.Max(0, seconds ?? 0))
		};
		var ships = Ships.Select(s => s.ShipId == id ? moved : s).ToList();
		return new ShipFleet(Sort(ships), ShipyardSystem, ShipyardStation, IsKnown);
	}

	private static FleetShip Create(StoredShip ship, string? system, string? station) => new(
		ship.ShipId,
		ship.ShipType,
		ShipNames.Display(ship.ShipType, ship.ShipTypeLocalised),
		ship.Name?.Trim() ?? string.Empty,
		string.IsNullOrWhiteSpace(system) ? null : system,
		string.IsNullOrWhiteSpace(station) ? null : station,
		ship.Value,
		ship.Hot,
		ship.InTransit);

	private static List<FleetShip> Sort(List<FleetShip> ships)
	{
		ships.Sort((a, b) =>
		{
			var system = string.Compare(a.System, b.System, StringComparison.OrdinalIgnoreCase);
			return system != 0 ? system : string.Compare(a.TypeName, b.TypeName, StringComparison.OrdinalIgnoreCase);
		});
		return ships;
	}
}
