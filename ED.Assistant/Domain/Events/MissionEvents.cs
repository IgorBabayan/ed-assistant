namespace ED.Assistant.Domain.Events;

/// <summary>The missions the commander has at login; only id, name and seconds left.</summary>
public sealed class MissionsEvent : BaseJournalEvent
{
	internal const string EventName = "Missions";

	[JsonPropertyName("Active")]
	public List<MissionSummary>? Active { get; set; }
}

public sealed class MissionSummary
{
	[JsonPropertyName("MissionID")]
	public long MissionId { get; set; }

	/// <summary>The game's symbol: "Mission_Courier_name".</summary>
	[JsonPropertyName("Name")]
	public string? Name { get; set; }

	/// <summary>Seconds left at the event's time.</summary>
	[JsonPropertyName("Expires")]
	public long Expires { get; set; }

	[JsonPropertyName("PassengerMission")]
	public bool PassengerMission { get; set; }
}

/// <summary>A mission taken from a mission board, with everything the tracker shows.</summary>
public sealed class MissionAcceptedEvent : BaseJournalEvent
{
	internal const string EventName = "MissionAccepted";

	[JsonPropertyName("MissionID")]
	public long MissionId { get; set; }

	[JsonPropertyName("Name")]
	public string? Name { get; set; }

	/// <summary>"Deliver 12 units of Gold".</summary>
	[JsonPropertyName("LocalisedName")]
	public string? LocalisedName { get; set; }

	[JsonPropertyName("Faction")]
	public string? Faction { get; set; }

	[JsonPropertyName("DestinationSystem")]
	public string? DestinationSystem { get; set; }

	[JsonPropertyName("DestinationStation")]
	public string? DestinationStation { get; set; }

	[JsonPropertyName("DestinationSettlement")]
	public string? DestinationSettlement { get; set; }

	/// <summary>UTC; missing for missions that never expire.</summary>
	[JsonPropertyName("Expiry")]
	public DateTime? Expiry { get; set; }

	[JsonPropertyName("Reward")]
	public long? Reward { get; set; }

	[JsonPropertyName("Commodity_Localised")]
	public string? CommodityLocalised { get; set; }

	[JsonPropertyName("Count")]
	public int? Count { get; set; }

	[JsonPropertyName("KillCount")]
	public int? KillCount { get; set; }

	[JsonPropertyName("PassengerCount")]
	public int? PassengerCount { get; set; }

	[JsonPropertyName("Wing")]
	public bool Wing { get; set; }
}

/// <summary>
/// A mission that left the list: MissionCompleted, MissionFailed and MissionAbandoned. The
/// completion's material rewards are read separately (MissionMaterialsEvent).
/// </summary>
public sealed class MissionEndedEvent : BaseJournalEvent
{
	internal const string CompletedEventName = "MissionCompleted";
	internal const string FailedEventName = "MissionFailed";
	internal const string AbandonedEventName = "MissionAbandoned";

	[JsonPropertyName("MissionID")]
	public long MissionId { get; set; }

	/// <summary>Completed: the credits paid.</summary>
	[JsonPropertyName("Reward")]
	public long? Reward { get; set; }
}

/// <summary>The mission's goal is done: hand it in at a new destination (usually where it came from).</summary>
public sealed class MissionRedirectedEvent : BaseJournalEvent
{
	internal const string EventName = "MissionRedirected";

	[JsonPropertyName("MissionID")]
	public long MissionId { get; set; }

	[JsonPropertyName("NewDestinationSystem")]
	public string? NewDestinationSystem { get; set; }

	[JsonPropertyName("NewDestinationStation")]
	public string? NewDestinationStation { get; set; }
}
