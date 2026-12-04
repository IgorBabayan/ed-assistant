namespace ED.Assistant.Domain.Events;

/// <summary>
/// The commander's fleet carrier, written when its management screen opens. Squadron carriers
/// (CarrierType "SquadronCarrier") write the same events; the assistant follows the own carrier only.
/// </summary>
public sealed class CarrierStatsEvent : BaseJournalEvent
{
	internal const string EventName = "CarrierStats";

	[JsonPropertyName("CarrierID")]
	public long CarrierId { get; set; }

	[JsonPropertyName("CarrierType")]
	public string? CarrierType { get; set; }

	[JsonPropertyName("Callsign")]
	public string? Callsign { get; set; }

	[JsonPropertyName("Name")]
	public string? Name { get; set; }

	/// <summary>"all", "squadron", "friends", "squadronfriends", "none".</summary>
	[JsonPropertyName("DockingAccess")]
	public string? DockingAccess { get; set; }

	[JsonPropertyName("AllowNotorious")]
	public bool AllowNotorious { get; set; }

	/// <summary>Tritium in the carrier's tank, tons (0…1000).</summary>
	[JsonPropertyName("FuelLevel")]
	public int FuelLevel { get; set; }

	[JsonPropertyName("JumpRangeCurr")]
	public double JumpRangeCurr { get; set; }

	[JsonPropertyName("JumpRangeMax")]
	public double JumpRangeMax { get; set; }

	[JsonPropertyName("PendingDecommission")]
	public bool PendingDecommission { get; set; }

	[JsonPropertyName("SpaceUsage")]
	public CarrierSpaceUsage? SpaceUsage { get; set; }

	[JsonPropertyName("Finance")]
	public CarrierFinance? Finance { get; set; }
}

public sealed class CarrierSpaceUsage
{
	[JsonPropertyName("TotalCapacity")]
	public int TotalCapacity { get; set; }

	[JsonPropertyName("Cargo")]
	public int Cargo { get; set; }

	[JsonPropertyName("FreeSpace")]
	public int FreeSpace { get; set; }
}

/// <summary>The carrier's bank: CarrierStats.Finance, and the CarrierFinance event itself.</summary>
public class CarrierFinance : BaseJournalEvent
{
	internal const string EventName = "CarrierFinance";

	[JsonPropertyName("CarrierID")]
	public long CarrierId { get; set; }

	[JsonPropertyName("CarrierBalance")]
	public long CarrierBalance { get; set; }

	/// <summary>Kept aside for the weekly upkeep.</summary>
	[JsonPropertyName("ReserveBalance")]
	public long ReserveBalance { get; set; }

	[JsonPropertyName("AvailableBalance")]
	public long AvailableBalance { get; set; }
}

/// <summary>A jump scheduled: the carrier leaves at <see cref="DepartureTime"/>.</summary>
public sealed class CarrierJumpRequestEvent : BaseJournalEvent
{
	internal const string EventName = "CarrierJumpRequest";

	[JsonPropertyName("CarrierID")]
	public long CarrierId { get; set; }

	[JsonPropertyName("CarrierType")]
	public string? CarrierType { get; set; }

	[JsonPropertyName("SystemName")]
	public string? SystemName { get; set; }

	[JsonPropertyName("Body")]
	public string? Body { get; set; }

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }

	/// <summary>UTC; older journals don't have it (then about 15 minutes after the request).</summary>
	[JsonPropertyName("DepartureTime")]
	public DateTime? DepartureTime { get; set; }
}

/// <summary>
/// The carrier's whereabouts or tank: CarrierLocation (at login), CarrierJumpCancelled and
/// CarrierDepositFuel. One class, a few optional fields each.
/// </summary>
public sealed class CarrierUpdateEvent : BaseJournalEvent
{
	internal const string LocationEventName = "CarrierLocation";
	internal const string CancelledEventName = "CarrierJumpCancelled";
	internal const string FuelEventName = "CarrierDepositFuel";

	[JsonPropertyName("CarrierID")]
	public long CarrierId { get; set; }

	[JsonPropertyName("CarrierType")]
	public string? CarrierType { get; set; }

	/// <summary>Location: where the carrier is.</summary>
	[JsonPropertyName("StarSystem")]
	public string? StarSystem { get; set; }

	[JsonPropertyName("SystemAddress")]
	public long? SystemAddress { get; set; }

	/// <summary>Fuel deposit: the tank after it.</summary>
	[JsonPropertyName("Total")]
	public int? Total { get; set; }
}

/// <summary>Credits moved between the commander and the carrier.</summary>
public sealed class CarrierBankTransferEvent : BaseJournalEvent
{
	internal const string EventName = "CarrierBankTransfer";

	[JsonPropertyName("CarrierID")]
	public long CarrierId { get; set; }

	[JsonPropertyName("CarrierBalance")]
	public long CarrierBalance { get; set; }
}
