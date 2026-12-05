namespace ED.Assistant.Domain.Events;

public class LoadGameEvent : BaseJournalEvent
{
	internal const string EventName = "LoadGame";

	[JsonPropertyName("Ship")]
	public string Ship { get; set; } = string.Empty;

	/// <summary>The game's own name of the ship or suit, when the journal has one.</summary>
	[JsonPropertyName("Ship_Localised")]
	public string? ShipLocalised { get; set; }

	[JsonPropertyName("ShipName")]
	public string ShipName { get; set; } = string.Empty;

	[JsonPropertyName("ShipIdent")]
	public string ShipIdent { get; set; } = string.Empty;

	[JsonPropertyName("FuelLevel")]
	public double FuelLevel { get; set; }

	[JsonPropertyName("FuelCapacity")]
	public double FuelCapacity { get; set; }

	[JsonPropertyName("Credits")]
	public decimal Credits { get; set; }

	[JsonIgnore]
	public string ShipFullTitle => $"{Ship} {ShipName} ({ShipIdent})";
}
