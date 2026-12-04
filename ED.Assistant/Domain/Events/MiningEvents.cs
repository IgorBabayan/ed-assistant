namespace ED.Assistant.Domain.Events;

/// <summary>A prospector limpet reached an asteroid.</summary>
public sealed class ProspectedAsteroidEvent : BaseJournalEvent
{
	internal const string EventName = "ProspectedAsteroid";

	[JsonPropertyName("Materials")]
	public List<ProspectedMaterial>? Materials { get; set; }

	/// <summary>"$AsteroidMaterialContent_High;".</summary>
	[JsonPropertyName("Content")]
	public string? Content { get; set; }

	/// <summary>"Material Content: High".</summary>
	[JsonPropertyName("Content_Localised")]
	public string? ContentLocalised { get; set; }

	/// <summary>Percent of the asteroid left to mine, 0…100.</summary>
	[JsonPropertyName("Remaining")]
	public double Remaining { get; set; }

	/// <summary>Core mining: the material of the asteroid's core ("Alexandrite").</summary>
	[JsonPropertyName("MotherlodeMaterial")]
	public string? MotherlodeMaterial { get; set; }

	[JsonPropertyName("MotherlodeMaterial_Localised")]
	public string? MotherlodeMaterialLocalised { get; set; }
}

public sealed class ProspectedMaterial
{
	/// <summary>"platinum", "lowtemperaturediamond".</summary>
	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Name_Localised")]
	public string? NameLocalised { get; set; }

	/// <summary>Percent, 0…100.</summary>
	[JsonPropertyName("Proportion")]
	public double Proportion { get; set; }
}

/// <summary>One ton of a material refined into the cargo hold.</summary>
public sealed class MiningRefinedEvent : BaseJournalEvent
{
	internal const string EventName = "MiningRefined";

	/// <summary>"$painite_name;".</summary>
	[JsonPropertyName("Type")]
	public string Type { get; set; } = string.Empty;

	[JsonPropertyName("Type_Localised")]
	public string? TypeLocalised { get; set; }
}

/// <summary>A limpet launched: "Prospector", "Collection", "FuelTransfer", "Repair"...</summary>
public sealed class LaunchDroneEvent : BaseJournalEvent
{
	internal const string EventName = "LaunchDrone";

	[JsonPropertyName("Type")]
	public string Type { get; set; } = string.Empty;
}

/// <summary>A motherlode's core broke open.</summary>
public sealed class AsteroidCrackedEvent : BaseJournalEvent
{
	internal const string EventName = "AsteroidCracked";
}

/// <summary>
/// The cargo hold. The journal lists the items only at login; later lines only give the total
/// (the items go to Cargo.json), so the limpet count is kept up to date from launches and purchases.
/// </summary>
public sealed class CargoEvent : BaseJournalEvent
{
	internal const string EventName = "Cargo";

	/// <summary>"Ship" or "SRV".</summary>
	[JsonPropertyName("Vessel")]
	public string? Vessel { get; set; }

	[JsonPropertyName("Count")]
	public int Count { get; set; }

	[JsonPropertyName("Inventory")]
	public List<CargoItem>? Inventory { get; set; }
}

public sealed class CargoItem
{
	/// <summary>"drones" for limpets.</summary>
	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}

/// <summary>Limpets bought (BuyDrones) or sold (SellDrones).</summary>
public sealed class DronesTradeEvent : BaseJournalEvent
{
	internal const string BuyEventName = "BuyDrones";
	internal const string SellEventName = "SellDrones";

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}

/// <summary>Cargo thrown overboard; only limpets matter to the miner's counters.</summary>
public sealed class EjectCargoEvent : BaseJournalEvent
{
	internal const string EventName = "EjectCargo";

	[JsonPropertyName("Type")]
	public string Type { get; set; } = string.Empty;

	[JsonPropertyName("Count")]
	public int Count { get; set; }
}
