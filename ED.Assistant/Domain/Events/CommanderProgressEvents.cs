namespace ED.Assistant.Domain.Events;

/// <summary>
/// EngineerProgress: at login the whole list ("Engineers"), later one engineer at a time (the
/// fields of <see cref="EngineerProgressItem"/> on the event itself).
/// </summary>
public sealed class EngineerProgressEvent : BaseJournalEvent
{
	internal const string EventName = "EngineerProgress";

	/// <summary>Login: every engineer the commander has heard of.</summary>
	[JsonPropertyName("Engineers")]
	public List<EngineerProgressItem>? Engineers { get; set; }

	[JsonPropertyName("Engineer")]
	public string? Engineer { get; set; }

	[JsonPropertyName("Progress")]
	public string? Progress { get; set; }

	[JsonPropertyName("Rank")]
	public int? Rank { get; set; }

	[JsonPropertyName("RankProgress")]
	public int? RankProgress { get; set; }

	/// <summary>The one engineer this update is about; null for the login list.</summary>
	public EngineerProgressItem? Single => string.IsNullOrWhiteSpace(Engineer)
		? null
		: new EngineerProgressItem { Engineer = Engineer, Progress = Progress, Rank = Rank, RankProgress = RankProgress };
}

public sealed class EngineerProgressItem
{
	[JsonPropertyName("Engineer")]
	public string? Engineer { get; set; }

	/// <summary>"Known", "Invited", "Acquainted", "Unlocked" or "Barred".</summary>
	[JsonPropertyName("Progress")]
	public string? Progress { get; set; }

	/// <summary>The grade unlocked with the engineer (1–5); only once unlocked.</summary>
	[JsonPropertyName("Rank")]
	public int? Rank { get; set; }

	/// <summary>Percent of the way to the next grade.</summary>
	[JsonPropertyName("RankProgress")]
	public int? RankProgress { get; set; }
}

/// <summary>Progress (at login): percent of the way to the next rank of each kind.</summary>
public sealed class RankProgressEvent : BaseJournalEvent
{
	internal const string EventName = "Progress";

	[JsonPropertyName("Combat")] public int? Combat { get; set; }
	[JsonPropertyName("Trade")] public int? Trade { get; set; }
	[JsonPropertyName("Explore")] public int? Explore { get; set; }
	[JsonPropertyName("Soldier")] public int? Soldier { get; set; }
	[JsonPropertyName("Exobiologist")] public int? Exobiologist { get; set; }
	[JsonPropertyName("CQC")] public int? CQC { get; set; }
	[JsonPropertyName("Federation")] public int? Federation { get; set; }
	[JsonPropertyName("Empire")] public int? Empire { get; set; }
}

/// <summary>Promotion: the new rank of the one kind that went up (the other fields are absent).</summary>
public sealed class PromotionEvent : BaseJournalEvent
{
	internal const string EventName = "Promotion";

	[JsonPropertyName("Combat")] public int? Combat { get; set; }
	[JsonPropertyName("Trade")] public int? Trade { get; set; }
	[JsonPropertyName("Explore")] public int? Explore { get; set; }
	[JsonPropertyName("Soldier")] public int? Soldier { get; set; }
	[JsonPropertyName("Exobiologist")] public int? Exobiologist { get; set; }
	[JsonPropertyName("CQC")] public int? CQC { get; set; }
	[JsonPropertyName("Federation")] public int? Federation { get; set; }
	[JsonPropertyName("Empire")] public int? Empire { get; set; }
}

/// <summary>Reputation (at login): standing with each superpower, -100 to 100.</summary>
public sealed class ReputationEvent : BaseJournalEvent
{
	internal const string EventName = "Reputation";

	[JsonPropertyName("Empire")] public double? Empire { get; set; }
	[JsonPropertyName("Federation")] public double? Federation { get; set; }
	[JsonPropertyName("Alliance")] public double? Alliance { get; set; }
	[JsonPropertyName("Independent")] public double? Independent { get; set; }
}
