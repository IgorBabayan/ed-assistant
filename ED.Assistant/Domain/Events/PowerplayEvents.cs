namespace ED.Assistant.Domain.Events;

/// <summary>
/// The commander's Powerplay events: Powerplay (at login), PowerplayMerits, PowerplayRank,
/// PowerplayJoin, PowerplayLeave, PowerplayDefect and PowerplaySalary. One class, a few optional
/// fields each.
/// </summary>
public sealed class PowerplayEvent : BaseJournalEvent
{
	internal const string StatusEventName = "Powerplay";
	internal const string MeritsEventName = "PowerplayMerits";
	internal const string RankEventName = "PowerplayRank";
	internal const string JoinEventName = "PowerplayJoin";
	internal const string LeaveEventName = "PowerplayLeave";
	internal const string DefectEventName = "PowerplayDefect";
	internal const string SalaryEventName = "PowerplaySalary";

	[JsonPropertyName("Power")]
	public string? Power { get; set; }

	[JsonPropertyName("Rank")]
	public int? Rank { get; set; }

	/// <summary>Status: the merits held.</summary>
	[JsonPropertyName("Merits")]
	public long? Merits { get; set; }

	/// <summary>Status: seconds pledged.</summary>
	[JsonPropertyName("TimePledged")]
	public long? TimePledged { get; set; }

	[JsonPropertyName("MeritsGained")]
	public long? MeritsGained { get; set; }

	[JsonPropertyName("TotalMerits")]
	public long? TotalMerits { get; set; }

	/// <summary>Defect: the new power.</summary>
	[JsonPropertyName("ToPower")]
	public string? ToPower { get; set; }

	/// <summary>Salary: credits paid.</summary>
	[JsonPropertyName("Amount")]
	public long? Amount { get; set; }
}

/// <summary>
/// The Powerplay part of FSDJump, Location and CarrierJump: who holds the system and how firmly.
/// Those events derive from it, so the fields are read in the same pass as the rest.
/// </summary>
public abstract class SystemPowerplayEvent : BaseJournalEvent
{
	[JsonPropertyName("ControllingPower")]
	public string? ControllingPower { get; set; }

	[JsonPropertyName("Powers")]
	public List<string>? Powers { get; set; }

	/// <summary>"Exploited", "Fortified", "Stronghold", "Unoccupied", "Contested"...</summary>
	[JsonPropertyName("PowerplayState")]
	public string? PowerplayState { get; set; }

	/// <summary>0…1 (can go past 1 when over-reinforced).</summary>
	[JsonPropertyName("PowerplayStateControlProgress")]
	public double? ControlProgress { get; set; }

	[JsonPropertyName("PowerplayStateReinforcement")]
	public long? Reinforcement { get; set; }

	[JsonPropertyName("PowerplayStateUndermining")]
	public long? Undermining { get; set; }

	/// <summary>Unoccupied or contested systems: each power's progress towards taking it.</summary>
	[JsonPropertyName("PowerplayConflictProgress")]
	public List<PowerConflictProgress>? ConflictProgress { get; set; }
}

public sealed class PowerConflictProgress
{
	[JsonPropertyName("Power")]
	public string? Power { get; set; }

	/// <summary>0…1.</summary>
	[JsonPropertyName("ConflictProgress")]
	public double Progress { get; set; }
}
