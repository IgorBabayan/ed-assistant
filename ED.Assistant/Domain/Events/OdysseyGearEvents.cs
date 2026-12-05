namespace ED.Assistant.Domain.Events;

/// <summary>
/// SuitLoadout (at login and on boarding), SwitchSuitLoadout and CreateSuitLoadout: a loadout's
/// suit and weapons.
/// </summary>
public sealed class SuitLoadoutEvent : BaseJournalEvent
{
	internal const string EventName = "SuitLoadout";
	internal const string SwitchEventName = "SwitchSuitLoadout";
	internal const string CreateEventName = "CreateSuitLoadout";

	[JsonPropertyName("SuitID")] public long SuitId { get; set; }

	/// <summary>"utilitysuit_class3".</summary>
	[JsonPropertyName("SuitName")] public string? SuitName { get; set; }

	[JsonPropertyName("SuitName_Localised")] public string? SuitNameLocalised { get; set; }

	[JsonPropertyName("SuitMods")] public List<string>? SuitMods { get; set; }

	[JsonPropertyName("LoadoutID")] public long LoadoutId { get; set; }

	[JsonPropertyName("LoadoutName")] public string? LoadoutName { get; set; }

	[JsonPropertyName("Modules")] public List<SuitLoadoutModule>? Modules { get; set; }
}

public sealed class SuitLoadoutModule
{
	/// <summary>"PrimaryWeapon1", "PrimaryWeapon2", "SecondaryWeapon".</summary>
	[JsonPropertyName("SlotName")] public string? SlotName { get; set; }

	[JsonPropertyName("SuitModuleID")] public long SuitModuleId { get; set; }

	/// <summary>"wpn_m_assaultrifle_kinetic_fauto".</summary>
	[JsonPropertyName("ModuleName")] public string? ModuleName { get; set; }

	[JsonPropertyName("ModuleName_Localised")] public string? ModuleNameLocalised { get; set; }

	[JsonPropertyName("Class")] public int Class { get; set; }

	[JsonPropertyName("WeaponMods")] public List<string>? WeaponMods { get; set; }
}

/// <summary>
/// BuySuit, BuyWeapon, SellSuit, SellWeapon, UpgradeSuit and UpgradeWeapon: one suit
/// (SuitID) or weapon (SuitModuleID) bought, sold or taken to a new class.
/// </summary>
public sealed class GearChangeEvent : BaseJournalEvent
{
	internal const string BuySuitEventName = "BuySuit";
	internal const string BuyWeaponEventName = "BuyWeapon";
	internal const string SellSuitEventName = "SellSuit";
	internal const string SellWeaponEventName = "SellWeapon";
	internal const string UpgradeSuitEventName = "UpgradeSuit";
	internal const string UpgradeWeaponEventName = "UpgradeWeapon";

	[JsonPropertyName("Name")] public string? Name { get; set; }

	[JsonPropertyName("Name_Localised")] public string? NameLocalised { get; set; }

	[JsonPropertyName("SuitID")] public long? SuitId { get; set; }

	[JsonPropertyName("SuitModuleID")] public long? SuitModuleId { get; set; }

	/// <summary>The class after an upgrade, or of a weapon bought.</summary>
	[JsonPropertyName("Class")] public int? Class { get; set; }

	[JsonPropertyName("SuitMods")] public List<string>? SuitMods { get; set; }

	[JsonPropertyName("WeaponMods")] public List<string>? WeaponMods { get; set; }
}

/// <summary>LoadoutEquipModule and LoadoutRemoveModule: a weapon put into, or taken out of, a loadout's slot.</summary>
public sealed class LoadoutModuleEvent : BaseJournalEvent
{
	internal const string EquipEventName = "LoadoutEquipModule";
	internal const string RemoveEventName = "LoadoutRemoveModule";

	[JsonPropertyName("LoadoutID")] public long LoadoutId { get; set; }

	[JsonPropertyName("LoadoutName")] public string? LoadoutName { get; set; }

	[JsonPropertyName("SuitID")] public long SuitId { get; set; }

	[JsonPropertyName("SlotName")] public string? SlotName { get; set; }

	[JsonPropertyName("SuitModuleID")] public long SuitModuleId { get; set; }

	[JsonPropertyName("ModuleName")] public string? ModuleName { get; set; }

	[JsonPropertyName("ModuleName_Localised")] public string? ModuleNameLocalised { get; set; }

	[JsonPropertyName("Class")] public int? Class { get; set; }

	[JsonPropertyName("WeaponMods")] public List<string>? WeaponMods { get; set; }
}
