using System.Globalization;
using System.Text.Json;

namespace ED.Assistant.Presentation.Helpers.Journal;

/// <summary>One row of the Metadata table: a top-level value of the event.</summary>
public sealed record JournalField(string Key, string Value);

/// <summary>
/// One readable line per journal event for the Journal table ("Organic scan: Bacterium (sample)").
/// Known events get their own wording, the others list their first values.
/// </summary>
public static class JournalSummary
{
	private const int FallbackValues = 3;

	private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "timestamp", "event" };

	public static string Describe(string eventName, JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object)
			return string.Empty;

		return eventName switch
		{
			"Music" => $"Music track: {Text(root, "MusicTrack")}",
			"Shutdown" => "Game shutdown",
			"Fileheader" => $"Journal started: Elite Dangerous {Text(root, "gameversion")}".TrimEnd(),
			"LoadGame" => $"Game loaded: CMDR {Text(root, "Commander")} ({Text(root, "Ship_Localised", "Ship")})",
			"Commander" => $"Commander: {Text(root, "Name")}",
			"ScanOrganic" => $"Organic scan: {Text(root, "Species_Localised", "Genus_Localised", "Species")} ({Text(root, "ScanType").ToLowerInvariant()})",
			"SellOrganicData" => $"Sold organic data: {Count(root, "BioData")} species",
			"Embark" or "Disembark" =>
				$"{eventName}ed (SRV: {YesNo(root, "SRV")}, Taxi: {YesNo(root, "Taxi")}, Multicrew: {YesNo(root, "Multicrew")})",
			"Liftoff" or "Touchdown" =>
				$"{eventName} ({(Bool(root, "PlayerControlled") == false ? "Auto" : "Player-controlled")}){At(root, "Body")}",
			"FSDJump" or "CarrierJump" => $"Jumped to {Text(root, "StarSystem")}{Distance(root)}",
			"FSDTarget" => $"Target: {Text(root, "Name")}",
			"StartJump" => Text(root, "JumpType") == "Hyperspace" ? $"Jumping to {Text(root, "StarSystem")}" : "Entering supercruise",
			"Location" => $"Location: {Text(root, "StarSystem")}{At(root, "Body")}",
			"SupercruiseEntry" => $"Supercruise in {Text(root, "StarSystem")}",
			"SupercruiseExit" => $"Dropped at {Text(root, "Body")}",
			"ApproachBody" => $"Approaching {Text(root, "Body")}",
			"LeaveBody" => $"Leaving {Text(root, "Body")}",
			"Docked" => $"Docked at {Text(root, "StationName")}",
			"Undocked" => $"Undocked from {Text(root, "StationName")}",
			"Scan" => $"Scan: {Text(root, "BodyName")} ({Text(root, "PlanetClass", "StarType")}){(Bool(root, "WasDiscovered") == false ? ", first discovery" : string.Empty)}",
			"FSSDiscoveryScan" => $"Discovery scan: {Number(root, "BodyCount")} bodies, {Number(root, "NonBodyCount")} signals",
			"FSSAllBodiesFound" => $"All {Number(root, "Count")} bodies found in {Text(root, "SystemName")}",
			"FSSBodySignals" or "SAASignalsFound" => $"Signals on {Text(root, "BodyName")}: {Signals(root)}",
			"FSSSignalDiscovered" => $"Signal: {Text(root, "SignalName_Localised", "SignalName")}",
			"SAAScanComplete" => $"Mapped {Text(root, "BodyName")} with {Number(root, "ProbesUsed")} probes",
			"CodexEntry" => $"Codex: {Text(root, "Name_Localised", "Name")}",
			"Loadout" => $"Loadout: {Text(root, "Ship")} \"{Text(root, "ShipName")}\" ({Text(root, "ShipIdent")})",
			"ShipLocker" => root.TryGetProperty("Items", out _) ? $"Ship locker: {LockerCount(root)} items" : "Ship locker updated",
			"SuitLoadout" => $"Suit loadout: {Text(root, "LoadoutName")} ({Text(root, "SuitName_Localised", "SuitName")})",
			"Backpack" => "Backpack contents updated",
			"LaunchSRV" => $"Launched SRV: {Text(root, "SRVType_Localised", "SRVType")}",
			"DockSRV" => $"Docked SRV: {Text(root, "SRVType_Localised", "SRVType")}",
			"FuelScoop" => $"Fuel scooped: {Number(root, "Scooped")} t (tank {Number(root, "Total")} t)",
			"MaterialCollected" => $"Collected {Number(root, "Count")} × {Text(root, "Name_Localised", "Name")}",
			"MarketBuy" => $"Bought {Number(root, "Count")} × {Text(root, "Type_Localised", "Type")}",
			"MarketSell" => $"Sold {Number(root, "Count")} × {Text(root, "Type_Localised", "Type")}",
			"ReceiveText" => $"{Text(root, "From_Localised", "From")}: {Text(root, "Message_Localised", "Message")}",
			"Died" => "Ship destroyed",
			_ => Fallback(root)
		};
	}

	/// <summary>Top-level single values (no arrays or objects) for the Metadata table.</summary>
	public static IReadOnlyList<JournalField> Metadata(JsonElement root)
	{
		if (root.ValueKind != JsonValueKind.Object)
			return [];

		return
		[
			.. root.EnumerateObject()
				.Where(p => !Skipped.Contains(p.Name) && IsValue(p.Value))
				.Select(p => new JournalField(p.Name, Value(p.Value)))
		];
	}

	private static string Fallback(JsonElement root)
	{
		var values = root.EnumerateObject()
			.Where(p => !Skipped.Contains(p.Name) && IsValue(p.Value) && !p.Name.EndsWith("ID", StringComparison.Ordinal))
			.Take(FallbackValues)
			.Select(p => $"{p.Name}: {Value(p.Value)}")
			.ToArray();

		return values.Length == 0 ? string.Empty : string.Join(" · ", values);
	}

	private static bool IsValue(JsonElement value) =>
		value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;

	private static string Value(JsonElement value) => value.ValueKind switch
	{
		JsonValueKind.String => value.GetString() ?? string.Empty,
		JsonValueKind.True => "Yes",
		JsonValueKind.False => "No",
		_ => value.GetRawText()
	};

	/// <summary>The first of <paramref name="names"/> present with a text, or empty.</summary>
	private static string Text(JsonElement root, params string[] names)
	{
		foreach (var name in names)
		{
			if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
			    value.GetString() is { Length: > 0 } text)
				return text;
		}

		return string.Empty;
	}

	private static bool? Bool(JsonElement root, string name) =>
		root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
			? value.GetBoolean()
			: null;

	private static string YesNo(JsonElement root, string name) => Bool(root, name) == true ? "Yes" : "No";

	private static string Number(JsonElement root, string name) =>
		root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
			? value.TryGetInt64(out var whole)
				? whole.ToString("N0", CultureInfo.InvariantCulture)
				: value.GetDouble().ToString("0.##", CultureInfo.InvariantCulture)
			: "?";

	private static int Count(JsonElement root, string name) =>
		root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : 0;

	private static int LockerCount(JsonElement root) =>
		Count(root, "Items") + Count(root, "Components") + Count(root, "Consumables") + Count(root, "Data");

	private static string At(JsonElement root, string name) =>
		Text(root, name) is { Length: > 0 } text ? $" at {text}" : string.Empty;

	private static string Distance(JsonElement root) =>
		root.TryGetProperty("JumpDist", out var value) && value.ValueKind == JsonValueKind.Number
			? $" ({value.GetDouble().ToString("0.##", CultureInfo.InvariantCulture)} ly)"
			: string.Empty;

	private static string Signals(JsonElement root)
	{
		if (!root.TryGetProperty("Signals", out var signals) || signals.ValueKind != JsonValueKind.Array)
			return "none";

		var parts = signals.EnumerateArray()
			.Select(s => $"{Number(s, "Count")} {Text(s, "Type_Localised", "Type")}")
			.ToArray();

		return parts.Length == 0 ? "none" : string.Join(", ", parts);
	}
}
