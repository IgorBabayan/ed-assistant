using System.Text.Json;

namespace ED.Assistant.Domain.Events;

/// <summary>Cartographic data sold (SellExplorationData and MultiSellExplorationData).</summary>
public sealed class SellExplorationDataEvent : BaseJournalEvent
{
	internal const string EventName = "SellExplorationData";
	internal const string MultiEventName = "MultiSellExplorationData";

	[JsonPropertyName("TotalEarnings")]
	public long TotalEarnings { get; set; }

	/// <summary>SellExplorationData: the systems whose data was sold.</summary>
	[JsonPropertyName("Systems")]
	public List<string>? Systems { get; set; }

	/// <summary>
	/// Systems first discovered: names in SellExplorationData, {"SystemName", "NumBodies"} objects
	/// in MultiSellExplorationData (where it's the list of every system sold).
	/// </summary>
	[JsonPropertyName("Discovered")]
	public JsonElement? Discovered { get; set; }

	/// <summary>Every system named by the sale; null when the line names none (sell everything).</summary>
	public IReadOnlyCollection<string>? SoldSystems()
	{
		HashSet<string>? names = null;
		if (Systems is not null)
			foreach (var system in Systems)
				Add(system);

		if (Discovered is { ValueKind: JsonValueKind.Array } discovered)
		{
			foreach (var item in discovered.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.String)
					Add(item.GetString());
				else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("SystemName", out var name) &&
				         name.ValueKind == JsonValueKind.String)
					Add(name.GetString());
			}
		}

		return names;

		void Add(string? name)
		{
			if (string.IsNullOrWhiteSpace(name))
				return;
			names ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			names.Add(name);
		}
	}
}

/// <summary>A surface mapped with probes.</summary>
public sealed class SaaScanCompleteEvent : BaseJournalEvent
{
	internal const string EventName = "SAAScanComplete";

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }

	[JsonPropertyName("BodyID")]
	public int BodyId { get; set; }
}

/// <summary>The commander died: unsold data is lost.</summary>
public sealed class DiedEvent : BaseJournalEvent
{
	internal const string EventName = "Died";
}

/// <summary>The game was closed.</summary>
public sealed class ShutdownEvent : BaseJournalEvent
{
	internal const string EventName = "Shutdown";
}

/// <summary>The hull took damage; written as it drops past each step.</summary>
public sealed class HullDamageEvent : BaseJournalEvent
{
	internal const string EventName = "HullDamage";

	/// <summary>0…1.</summary>
	[JsonPropertyName("Health")]
	public double Health { get; set; }

	/// <summary>The commander's own ship, not a fighter or a ship crewed in multicrew.</summary>
	[JsonPropertyName("PlayerPilot")]
	public bool PlayerPilot { get; set; }

	[JsonPropertyName("Fighter")]
	public bool Fighter { get; set; }
}

/// <summary>Bounty vouchers, combat bonds and other vouchers cashed in.</summary>
public sealed class RedeemVoucherEvent : BaseJournalEvent
{
	internal const string EventName = "RedeemVoucher";

	/// <summary>"bounty", "CombatBond", "settlement", "scannable", "codex"...</summary>
	[JsonPropertyName("Type")]
	public string Type { get; set; } = string.Empty;

	[JsonPropertyName("Amount")]
	public long Amount { get; set; }

	/// <summary>Combat bonds: the faction that paid.</summary>
	[JsonPropertyName("Faction")]
	public string? Faction { get; set; }

	/// <summary>Bounties: the factions that paid, each with its part.</summary>
	[JsonPropertyName("Factions")]
	public List<VoucherFaction>? Factions { get; set; }

	[JsonIgnore]
	public bool IsBounty => string.Equals(Type, "bounty", StringComparison.OrdinalIgnoreCase);

	[JsonIgnore]
	public bool IsCombatBond => string.Equals(Type, "CombatBond", StringComparison.OrdinalIgnoreCase);

	/// <summary>Combat vouchers count as combat earnings; the others (data, settlements) don't.</summary>
	[JsonIgnore]
	public bool IsCombat => IsBounty || IsCombatBond;
}

public sealed class VoucherFaction
{
	[JsonPropertyName("Faction")]
	public string? Faction { get; set; }

	[JsonPropertyName("Amount")]
	public long Amount { get; set; }
}

/// <summary>Goods sold at a market.</summary>
public sealed class MarketSellEvent : BaseJournalEvent
{
	internal const string EventName = "MarketSell";

	[JsonPropertyName("Count")]
	public int Count { get; set; }

	[JsonPropertyName("TotalSale")]
	public long TotalSale { get; set; }

	/// <summary>What the commander paid per unit; 0 for mined or collected goods.</summary>
	[JsonPropertyName("AvgPricePaid")]
	public long AvgPricePaid { get; set; }

	/// <summary>The profit: the sale minus what the goods cost.</summary>
	[JsonIgnore]
	public long Profit => TotalSale - AvgPricePaid * Count;
}
