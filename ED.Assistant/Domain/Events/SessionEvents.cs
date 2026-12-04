namespace ED.Assistant.Domain.Events;

/// <summary>Cartographic data sold (SellExplorationData and MultiSellExplorationData).</summary>
public sealed class SellExplorationDataEvent : BaseJournalEvent
{
	internal const string EventName = "SellExplorationData";
	internal const string MultiEventName = "MultiSellExplorationData";

	[JsonPropertyName("TotalEarnings")]
	public long TotalEarnings { get; set; }
}

/// <summary>A surface mapped with probes.</summary>
public sealed class SaaScanCompleteEvent : BaseJournalEvent
{
	internal const string EventName = "SAAScanComplete";

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }

	[JsonPropertyName("BodyID")]
	public int BodyId { get; set; }
}

/// <summary>The commander died: unsold data is lost.</summary>
public sealed class DiedEvent : BaseJournalEvent
{
	internal const string EventName = "Died";
}

/// <summary>The game was closed.</summary>
public sealed class ShutdownEvent : BaseJournalEvent
{
	internal const string EventName = "Shutdown";
}

/// <summary>The hull took damage; written as it drops past each step.</summary>
public sealed class HullDamageEvent : BaseJournalEvent
{
	internal const string EventName = "HullDamage";

	/// <summary>0…1.</summary>
	[JsonPropertyName("Health")]
	public double Health { get; set; }

	/// <summary>The commander's own ship, not a fighter or a ship crewed in multicrew.</summary>
	[JsonPropertyName("PlayerPilot")]
	public bool PlayerPilot { get; set; }

	[JsonPropertyName("Fighter")]
	public bool Fighter { get; set; }
}
