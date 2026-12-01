namespace ED.Assistant.Domain.Events;

/// <summary>Left the ship, SRV or taxi on foot.</summary>
public sealed class DisembarkEvent : BaseJournalEvent
{
	internal const string EventName = "Disembark";

	[JsonPropertyName("StarSystem")]
	public string StarSystem { get; set; } = string.Empty;

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }

	[JsonPropertyName("Body")]
	public string Body { get; set; } = string.Empty;

	[JsonPropertyName("BodyID")]
	public int BodyId { get; set; }

	[JsonPropertyName("OnStation")]
	public bool OnStation { get; set; }

	[JsonPropertyName("OnPlanet")]
	public bool OnPlanet { get; set; }
}
