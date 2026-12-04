using System.Text.Json;

namespace ED.Assistant.Domain.Events;

/// <summary>
/// The ship the commander flies, module by module. Written at login, after every outfitting
/// change and after a ship swap. Fields the assistant doesn't read are kept in
/// <see cref="Extra"/>, so the event can be written back whole for EDSY / Coriolis.
/// </summary>
public sealed class LoadoutEvent : BaseJournalEvent
{
	internal const string EventName = "Loadout";

	/// <summary>The game's symbol: "krait_mkii", "anaconda".</summary>
	[JsonPropertyName("Ship")]
	public string Ship { get; set; } = string.Empty;

	[JsonPropertyName("ShipID")]
	public long ShipId { get; set; }

	[JsonPropertyName("ShipName")]
	public string? ShipName { get; set; }

	[JsonPropertyName("ShipIdent")]
	public string? ShipIdent { get; set; }

	[JsonPropertyName("HullValue")]
	public long? HullValue { get; set; }

	[JsonPropertyName("ModulesValue")]
	public long? ModulesValue { get; set; }

	/// <summary>0…1.</summary>
	[JsonPropertyName("HullHealth")]
	public double? HullHealth { get; set; }

	[JsonPropertyName("UnladenMass")]
	public double? UnladenMass { get; set; }

	[JsonPropertyName("CargoCapacity")]
	public int? CargoCapacity { get; set; }

	[JsonPropertyName("MaxJumpRange")]
	public double? MaxJumpRange { get; set; }

	[JsonPropertyName("FuelCapacity")]
	public LoadoutFuel? FuelCapacity { get; set; }

	[JsonPropertyName("Rebuy")]
	public long? Rebuy { get; set; }

	[JsonPropertyName("Modules")]
	public List<LoadoutModule>? Modules { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class LoadoutFuel
{
	[JsonPropertyName("Main")]
	public double Main { get; set; }

	[JsonPropertyName("Reserve")]
	public double Reserve { get; set; }
}

public sealed class LoadoutModule
{
	/// <summary>"FrameShiftDrive", "Slot03_Size5", "MediumHardpoint1", "TinyHardpoint2".</summary>
	[JsonPropertyName("Slot")]
	public string Slot { get; set; } = string.Empty;

	/// <summary>The game's symbol: "int_hyperdrive_size5_class5", "hpt_pulselaser_gimbal_medium".</summary>
	[JsonPropertyName("Item")]
	public string Item { get; set; } = string.Empty;

	[JsonPropertyName("On")]
	public bool? On { get; set; }

	[JsonPropertyName("Priority")]
	public int? Priority { get; set; }

	/// <summary>0…1.</summary>
	[JsonPropertyName("Health")]
	public double? Health { get; set; }

	[JsonPropertyName("Value")]
	public long? Value { get; set; }

	[JsonPropertyName("Engineering")]
	public ModuleEngineering? Engineering { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class ModuleEngineering
{
	[JsonPropertyName("Engineer")]
	public string? Engineer { get; set; }

	/// <summary>"FSD_LongRange": see <c>EngineeringCatalog.FindBlueprint</c>.</summary>
	[JsonPropertyName("BlueprintName")]
	public string? BlueprintName { get; set; }

	/// <summary>Grade 1…5.</summary>
	[JsonPropertyName("Level")]
	public int Level { get; set; }

	/// <summary>Progress of the current grade, 0…1.</summary>
	[JsonPropertyName("Quality")]
	public double Quality { get; set; }

	[JsonPropertyName("ExperimentalEffect")]
	public string? ExperimentalEffect { get; set; }

	[JsonPropertyName("ExperimentalEffect_Localised")]
	public string? ExperimentalEffectLocalised { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>The ships kept at the shipyard the commander opened, and those kept elsewhere.</summary>
public sealed class StoredShipsEvent : BaseJournalEvent
{
	internal const string EventName = "StoredShips";

	[JsonPropertyName("StarSystem")]
	public string? StarSystem { get; set; }

	[JsonPropertyName("StationName")]
	public string? StationName { get; set; }

	[JsonPropertyName("MarketID")]
	public long MarketId { get; set; }

	[JsonPropertyName("ShipsHere")]
	public List<StoredShip>? ShipsHere { get; set; }

	[JsonPropertyName("ShipsRemote")]
	public List<StoredShip>? ShipsRemote { get; set; }
}

public sealed class StoredShip
{
	[JsonPropertyName("ShipID")]
	public long ShipId { get; set; }

	[JsonPropertyName("ShipType")]
	public string ShipType { get; set; } = string.Empty;

	[JsonPropertyName("ShipType_Localised")]
	public string? ShipTypeLocalised { get; set; }

	[JsonPropertyName("Name")]
	public string? Name { get; set; }

	[JsonPropertyName("Value")]
	public long Value { get; set; }

	[JsonPropertyName("Hot")]
	public bool Hot { get; set; }

	/// <summary>Remote ships only: where it is kept.</summary>
	[JsonPropertyName("StarSystem")]
	public string? StarSystem { get; set; }

	/// <summary>Remote ships only: still on its way to the shipyard it was sent to.</summary>
	[JsonPropertyName("InTransit")]
	public bool InTransit { get; set; }
}

/// <summary>
/// The shipyard events that move ships in or out of the fleet: ShipyardSwap, ShipyardBuy,
/// ShipyardSell, ShipyardTransfer and SellShipOnRebuy. One class, a few optional fields each.
/// </summary>
public sealed class ShipyardEvent : BaseJournalEvent
{
	internal const string SwapEventName = "ShipyardSwap";
	internal const string BuyEventName = "ShipyardBuy";
	internal const string SellEventName = "ShipyardSell";
	internal const string TransferEventName = "ShipyardTransfer";
	internal const string SellOnRebuyEventName = "SellShipOnRebuy";

	/// <summary>Swap, sell, transfer: the ship's type.</summary>
	[JsonPropertyName("ShipType")]
	public string? ShipType { get; set; }

	[JsonPropertyName("ShipType_Localised")]
	public string? ShipTypeLocalised { get; set; }

	/// <summary>Swap: the ship taken out; transfer: the ship sent for.</summary>
	[JsonPropertyName("ShipID")]
	public long? ShipId { get; set; }

	/// <summary>Swap, buy: the type of the ship left at the shipyard.</summary>
	[JsonPropertyName("StoreOldShip")]
	public string? StoreOldShip { get; set; }

	[JsonPropertyName("StoreShipID")]
	public long? StoreShipId { get; set; }

	/// <summary>
	/// Sell, sell on rebuy: the ship sold. SellShipOnRebuy spells it "SellShipId": names are read
	/// case-insensitively, so one property takes both.
	/// </summary>
	[JsonPropertyName("SellShipID")]
	public long? SellShipId { get; set; }

	/// <summary>Transfer: seconds until the ship arrives.</summary>
	[JsonPropertyName("TransferTime")]
	public long? TransferTime { get; set; }
}
