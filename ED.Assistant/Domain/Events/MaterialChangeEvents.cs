namespace ED.Assistant.Domain.Events;

/// <summary>A material and an amount, as the material events list them.</summary>
public sealed class MaterialAmount
{
	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}

/// <summary>MaterialCollected / MaterialDiscarded: one material picked up or thrown away.</summary>
public sealed class MaterialCountEvent : BaseJournalEvent
{
	internal const string CollectedEventName = "MaterialCollected";
	internal const string DiscardedEventName = "MaterialDiscarded";

	[JsonPropertyName("Category")]
	public string Category { get; set; } = string.Empty;

	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}

/// <summary>A swap at a material trader.</summary>
public sealed class MaterialTradeEvent : BaseJournalEvent
{
	internal const string EventName = "MaterialTrade";

	[JsonPropertyName("Paid")]
	public MaterialTradeSide? Paid { get; set; }

	[JsonPropertyName("Received")]
	public MaterialTradeSide? Received { get; set; }
}

public sealed class MaterialTradeSide
{
	[JsonPropertyName("Material")]
	public string Material { get; set; } = string.Empty;

	[JsonPropertyName("Quantity")]
	public int Quantity { get; set; }
}

/// <summary>An engineer applied a blueprint roll or an experimental effect.</summary>
public sealed class EngineerCraftEvent : BaseJournalEvent
{
	internal const string EventName = "EngineerCraft";

	[JsonPropertyName("Ingredients")]
	public List<MaterialAmount>? Ingredients { get; set; }
}

/// <summary>Synthesis (ammo, FSD injections...) and Technology Broker unlocks spend materials.</summary>
public sealed class MaterialsSpentEvent : BaseJournalEvent
{
	internal const string SynthesisEventName = "Synthesis";
	internal const string TechnologyBrokerEventName = "TechnologyBroker";

	[JsonPropertyName("Materials")]
	public List<MaterialAmount>? Materials { get; set; }
}

/// <summary>Only the material rewards of MissionCompleted.</summary>
public sealed class MissionMaterialsEvent : BaseJournalEvent
{
	internal const string EventName = "MissionCompleted";

	[JsonPropertyName("MaterialsReward")]
	public List<MaterialAmount>? MaterialsReward { get; set; }
}

/// <summary>Materials handed to an engineer to unlock them ("Type":"Materials").</summary>
public sealed class EngineerContributionEvent : BaseJournalEvent
{
	internal const string EventName = "EngineerContribution";

	[JsonPropertyName("Type")]
	public string Type { get; set; } = string.Empty;

	[JsonPropertyName("Material")]
	public string? Material { get; set; }

	[JsonPropertyName("Quantity")]
	public int Quantity { get; set; }
}

/// <summary>Materials donated to a community research goal.</summary>
public sealed class ScientificResearchEvent : BaseJournalEvent
{
	internal const string EventName = "ScientificResearch";

	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}
