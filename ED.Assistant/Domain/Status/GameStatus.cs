namespace ED.Assistant.Domain.Status;

/// <summary>
/// The part of the game's Status.json the assistant uses. The game rewrites the file whenever one
/// of its values changes (several times a second while moving), so this is a small value type.
/// </summary>
/// <param name="Latitude">Degrees; only while near a planet surface.</param>
/// <param name="Longitude">Degrees; only while near a planet surface.</param>
/// <param name="PlanetRadius">Metres; only while near a planet surface.</param>
/// <param name="BodyName">The body the position is on, when the game says it.</param>
/// <param name="FuelMain">Tonnes in the main tank; only while in a ship.</param>
/// <param name="GuiFocus">The panel or mode on screen: 9 the FSS, 10 the surface scanner (DSS), 0 none.</param>
/// <param name="DestinationName">The target selected in the ship (a body name when a body is targeted).</param>
public readonly record struct GameStatus(
	DateTimeOffset Timestamp,
	uint Flags,
	uint Flags2,
	double? Latitude,
	double? Longitude,
	double? PlanetRadius,
	string? BodyName,
	double? FuelMain = null,
	int GuiFocus = 0,
	string? DestinationName = null)
{
	/// <summary>GuiFocus while the Full Spectrum System Scanner (FSS) is open.</summary>
	public const int FssFocus = 9;

	/// <summary>GuiFocus while the surface scanner (DSS) is open.</summary>
	public const int SurfaceScannerFocus = 10;

	/// <summary>Flags bit 21: latitude and longitude are present.</summary>
	public const uint HasLatLongFlag = 1u << 21;

	/// <summary>Flags bit 19: the main tank is below 25%.</summary>
	public const uint LowFuelFlag = 1u << 19;

	/// <summary>Flags bit 20: heat above 100%, modules take damage.</summary>
	public const uint OverheatingFlag = 1u << 20;

	/// <summary>Flags bit 23: another ship is pulling the commander out of supercruise.</summary>
	public const uint BeingInterdictedFlag = 1u << 23;

	/// <summary>Flags bit 24: flying the ship (not a fighter or an SRV).</summary>
	public const uint InMainShipFlag = 1u << 24;

	/// <summary>Flags2 bit 0: the commander is on foot.</summary>
	public const uint OnFootFlag = 1u;

	/// <summary>A position on a planet surface that distances can be measured from.</summary>
	public bool HasPosition => Latitude is not null && Longitude is not null && PlanetRadius is > 0;

	public bool IsOnFoot => (Flags2 & OnFootFlag) != 0;

	public bool IsInMainShip => (Flags & InMainShipFlag) != 0;
	/// <summary>The commander has the surface scanner (DSS) open: mapping a body.</summary>
	public bool IsMappingSurface => GuiFocus == SurfaceScannerFocus;

	/// <summary>
	/// The body being mapped while the surface scanner is open: the body the ship is near, else the one targeted;
	/// null when not mapping.
	/// </summary>
	public string? MappingBody => IsMappingSurface ? BodyName ?? DestinationName : null;

	public bool IsLowFuel => (Flags & LowFuelFlag) != 0;
	public bool IsOverheating => (Flags & OverheatingFlag) != 0;
	public bool IsBeingInterdicted => (Flags & BeingInterdictedFlag) != 0;
}
