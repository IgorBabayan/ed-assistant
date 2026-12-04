namespace ED.Assistant.Domain.Events;

/// <summary>The ship entered orbital cruise around a body.</summary>
public sealed class ApproachBodyEvent : BaseJournalEvent
{
	internal const string EventName = "ApproachBody";

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }

	[JsonPropertyName("Body")]
	public string? Body { get; set; }

	[JsonPropertyName("BodyID")]
	public int BodyId { get; set; }
}

/// <summary>The commander was pulled out of supercruise (written once it's over).</summary>
public sealed class InterdictedEvent : BaseJournalEvent
{
	internal const string EventName = "Interdicted";

	/// <summary>The commander gave in rather than fought the tether.</summary>
	[JsonPropertyName("Submitted")]
	public bool Submitted { get; set; }

	[JsonPropertyName("Interdictor")]
	public string? Interdictor { get; set; }

	[JsonPropertyName("Interdictor_Localised")]
	public string? InterdictorLocalised { get; set; }

	/// <summary>Another commander, not an NPC.</summary>
	[JsonPropertyName("IsPlayer")]
	public bool IsPlayer { get; set; }
}
