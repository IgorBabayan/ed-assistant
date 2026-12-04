namespace ED.Assistant.Domain.Events;

/// <summary>A wanted target destroyed: a bounty voucher from each faction that wanted it.</summary>
public sealed class BountyEvent : BaseJournalEvent
{
	internal const string EventName = "Bounty";

	[JsonPropertyName("Rewards")]
	public List<BountyReward>? Rewards { get; set; }

	/// <summary>Skimmers and some on-foot kills: one faction, no list.</summary>
	[JsonPropertyName("Faction")]
	public string? Faction { get; set; }

	[JsonPropertyName("Faction_Localised")]
	public string? FactionLocalised { get; set; }

	[JsonPropertyName("Reward")]
	public long? Reward { get; set; }
}

public sealed class BountyReward
{
	[JsonPropertyName("Faction")]
	public string? Faction { get; set; }

	[JsonPropertyName("Faction_Localised")]
	public string? FactionLocalised { get; set; }

	[JsonPropertyName("Reward")]
	public long Reward { get; set; }
}

/// <summary>An enemy destroyed in a conflict zone: a combat bond from the side fought for.</summary>
public sealed class FactionKillBondEvent : BaseJournalEvent
{
	internal const string EventName = "FactionKillBond";

	[JsonPropertyName("Reward")]
	public long Reward { get; set; }

	[JsonPropertyName("AwardingFaction")]
	public string? AwardingFaction { get; set; }

	[JsonPropertyName("AwardingFaction_Localised")]
	public string? AwardingFactionLocalised { get; set; }
}
