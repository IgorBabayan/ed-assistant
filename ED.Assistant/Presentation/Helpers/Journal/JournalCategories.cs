using Material.Icons;

namespace ED.Assistant.Presentation.Helpers.Journal;

/// <summary>Groups of journal events for the chips of the Journal page; the key is also the Tag that colours a row.</summary>
public static class JournalCategories
{
	public const string All = "All";
	public const string Organic = "Organic";
	public const string Exploration = "Exploration";
	public const string Travel = "Travel";
	public const string Ship = "Ship";
	public const string OnFoot = "On-foot";
	public const string Cargo = "Cargo";
	public const string Other = "Other";

	public static IReadOnlyList<string> Keys { get; } = [All, Organic, Exploration, Travel, Ship, OnFoot, Cargo, Other];

	private static readonly Dictionary<string, string> ByEvent = Build();

	public static string Of(string? eventName) =>
		eventName is not null && ByEvent.TryGetValue(eventName, out var category) ? category : Other;

	public static MaterialIconKind CategoryIcon(string category) => category switch
	{
		All => MaterialIconKind.FormatListBulleted,
		Organic => MaterialIconKind.Leaf,
		Exploration => MaterialIconKind.Radar,
		Travel => MaterialIconKind.SwapHorizontal,
		Ship => MaterialIconKind.Rocket,
		OnFoot => MaterialIconKind.Walk,
		Cargo => MaterialIconKind.PackageVariantClosed,
		_ => MaterialIconKind.CodeTags
	};

	/// <summary>The glyph of an event's pill: a few events have their own, the others their group's.</summary>
	public static MaterialIconKind EventIcon(string? eventName) => eventName switch
	{
		"Music" => MaterialIconKind.MusicNote,
		"Shutdown" => MaterialIconKind.Power,
		"Fileheader" or "LoadGame" or "Commander" => MaterialIconKind.FileDocumentOutline,
		"Liftoff" => MaterialIconKind.AirplaneTakeoff,
		"Touchdown" => MaterialIconKind.AirplaneLanding,
		"Embark" => MaterialIconKind.Login,
		"Disembark" => MaterialIconKind.Logout,
		"FSDJump" or "CarrierJump" or "StartJump" => MaterialIconKind.RocketLaunch,
		"Docked" or "Undocked" => MaterialIconKind.Anchor,
		"LaunchSRV" or "DockSRV" => MaterialIconKind.CarSide,
		"Loadout" or "ModuleInfo" => MaterialIconKind.Wrench,
		"FuelScoop" or "RefuelAll" => MaterialIconKind.GasStation,
		"ReceiveText" or "SendText" => MaterialIconKind.MessageTextOutline,
		_ => CategoryIcon(Of(eventName))
	};

	private static Dictionary<string, string> Build()
	{
		var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

		void Add(string category, params string[] events)
		{
			foreach (var name in events)
				map[name] = category;
		}

		Add(Organic, "ScanOrganic", "SellOrganicData");
		Add(Exploration, "Scan", "FSSDiscoveryScan", "FSSAllBodiesFound", "FSSBodySignals", "FSSSignalDiscovered",
			"SAAScanComplete", "SAASignalsFound", "CodexEntry", "NavBeaconScan", "DiscoveryScan", "ScanBaryCentre",
			"SellExplorationData", "MultiSellExplorationData", "DataScanned");
		Add(Travel, "FSDJump", "FSDTarget", "StartJump", "SupercruiseEntry", "SupercruiseExit", "SupercruiseDestinationDrop",
			"Location", "CarrierJump", "ApproachBody", "LeaveBody", "ApproachSettlement", "Docked", "Undocked",
			"DockingRequested", "DockingGranted", "DockingDenied", "DockingCancelled", "DockingTimeout", "Touchdown",
			"Liftoff", "NavRoute", "NavRouteClear", "JetConeBoost", "BookTaxi", "BookDropship", "CancelTaxi",
			"CancelDropship", "USSDrop");
		Add(Ship, "Loadout", "ModuleInfo", "FuelScoop", "RefuelAll", "RefuelPartial", "Repair", "RepairAll", "HullDamage",
			"LaunchSRV", "DockSRV", "SRVDestroyed", "LaunchFighter", "DockFighter", "ShipyardSwap", "ShipyardBuy",
			"ShipyardSell", "ShipyardTransfer", "Resurrect", "Died", "HeatWarning", "HeatDamage", "ShieldState",
			"Interdicted", "Interdiction", "EscapeInterdiction", "UnderAttack", "AfmuRepairs", "Synthesis",
			"ModuleBuy", "ModuleSell", "ModuleStore", "ModuleRetrieve", "ModuleSwap", "StoredShips", "StoredModules",
			"Outfitting", "Shipyard", "SetUserShipName", "LowFuelWarning", "FighterDestroyed", "CockpitBreached");
		Add(OnFoot, "Embark", "Disembark", "SuitLoadout", "SwitchSuitLoadout", "CreateSuitLoadout", "DeleteSuitLoadout",
			"RenameSuitLoadout", "LoadoutEquipModule", "LoadoutRemoveModule", "Backpack", "BackpackChange",
			"BuyMicroResources", "SellMicroResources", "TradeMicroResources", "CollectItems", "DropItems",
			"UseConsumable", "BuySuit", "SellSuit", "UpgradeSuit", "BuyWeapon", "SellWeapon", "UpgradeWeapon");
		Add(Cargo, "Cargo", "ShipLocker", "Materials", "MaterialCollected", "MaterialDiscarded", "MaterialTrade",
			"MarketBuy", "MarketSell", "CollectCargo", "EjectCargo", "CargoTransfer", "EngineerCraft", "Market",
			"MiningRefined", "ProspectedAsteroid", "TechnologyBroker", "CargoDepot");

		return map;
	}
}
