using System.Globalization;
using ED.Assistant.Domain.Odyssey;

namespace ED.Assistant.Presentation.Helpers.Gear;

/// <summary>One material of an upgrade: how many it takes and how many the Ship Locker holds.</summary>
public sealed record MaterialNeedRow(string Name, string Section, int Need, int Have)
{
	public bool IsMissing => Have < Need;

	/// <summary>"12 / 15".</summary>
	public string Counts => $"{Have.ToString(CultureInfo.InvariantCulture)} / {Need.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>A slot of the worn loadout.</summary>
public sealed record LoadoutSlotRow(string Slot, string Name, string ClassText, string Mods);

/// <summary>One suit or weapon of the table.</summary>
/// <param name="NextUpgrade">"Class 4: ready", "Class 4: 3 of 6 materials short", "Top class".</param>
public sealed record GearRow(
	long Id,
	string Name,
	string Kind,
	int Class,
	string ClassText,
	string Mods,
	bool IsWorn,
	string NextUpgrade,
	bool CanUpgrade,
	bool IsNextReady);

/// <summary>The Suits &amp; weapons page, ready to bind.</summary>
public sealed record GearDisplay
{
	public static GearDisplay Empty { get; } = new();

	public string LoadoutName { get; init; } = "—";
	public bool HasLoadout { get; init; }
	public IReadOnlyList<LoadoutSlotRow> Loadout { get; init; } = [];

	public IReadOnlyList<GearRow> Rows { get; init; } = [];
	public bool HasGear { get; init; }

	public string Suits { get; init; } = "0";
	public string Weapons { get; init; } = "0";

	/// <summary>"2 of 5": items whose next class the Ship Locker already pays for.</summary>
	public string ReadyUpgrades { get; init; } = "—";

	/// <summary>The Ship Locker has been read (its first full journal line).</summary>
	public bool HasLocker { get; init; }

	public static GearDisplay From(OdysseyGear gear, IReadOnlyDictionary<string, int>? locker)
	{
		var items = gear.Items.ToList();
		var worn = WornIds(gear.Current);
		var rows = items
			.OrderBy(i => i.Kind)
			.ThenByDescending(i => worn.Contains(i.Id))
			.ThenByDescending(i => i.Class)
			.ThenBy(i => i.Name, StringComparer.Ordinal)
			.Select(i => Row(i, worn.Contains(i.Id), locker))
			.ToArray();
		var upgradable = rows.Count(r => r.CanUpgrade);

		return new GearDisplay
		{
			LoadoutName = gear.Current is { } loadout ? NameOr(loadout.Name, "Loadout") : "—",
			HasLoadout = gear.Current is not null,
			Loadout = gear.Current is { } current ? BuildLoadout(gear, current) : [],
			Rows = rows,
			HasGear = rows.Length > 0,
			Suits = items.Count(i => i.Kind == GearKind.Suit).ToString(CultureInfo.InvariantCulture),
			Weapons = items.Count(i => i.Kind == GearKind.Weapon).ToString(CultureInfo.InvariantCulture),
			ReadyUpgrades = locker is null || upgradable == 0
				? "—"
				: $"{rows.Count(r => r.IsNextReady).ToString(CultureInfo.InvariantCulture)} of {upgradable.ToString(CultureInfo.InvariantCulture)}",
			HasLocker = locker is not null
		};
	}

	/// <summary>What taking <paramref name="item"/> to <paramref name="targetClass"/> costs, against the Ship Locker.</summary>
	public static IReadOnlyList<MaterialNeedRow> Plan(GearItem item, int targetClass, IReadOnlyDictionary<string, int>? locker) =>
	[
		.. OdysseyCatalog.UpgradeCost(item.Kind, item.Name, item.Class, targetClass)
			.Select(m => new MaterialNeedRow(
				OdysseyCatalog.MaterialName(m.Symbol),
				OdysseyCatalog.Material(m.Symbol)?.Section.ToString() ?? string.Empty,
				m.Count,
				locker?.GetValueOrDefault(m.Symbol) ?? 0))
	];

	/// <summary>"Ready to upgrade at Pioneer Supplies" or "Short of 2 of 6 materials".</summary>
	public static string PlanSummary(IReadOnlyList<MaterialNeedRow> plan)
	{
		if (plan.Count == 0)
			return "Nothing to upgrade.";
		var missing = plan.Count(m => m.IsMissing);
		return missing == 0
			? "The Ship Locker has everything: upgrade at Pioneer Supplies."
			: $"Short of {missing.ToString(CultureInfo.InvariantCulture)} of {plan.Count.ToString(CultureInfo.InvariantCulture)} materials.";
	}

	/// <summary>Ship Locker counts by material symbol (stacks of the same material added up).</summary>
	public static IReadOnlyDictionary<string, int>? Locker(Domain.Events.ShipLockerEvent? locker)
	{
		if (locker is null)
			return null;
		var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var section in new[] { locker.Items, locker.Components, locker.Consumables, locker.Data })
		{
			foreach (var item in section ?? [])
			{
				if (!string.IsNullOrEmpty(item.Name))
					counts[item.Name] = counts.GetValueOrDefault(item.Name) + item.Count;
			}
		}
		return counts;
	}

	private static GearRow Row(GearItem item, bool isWorn, IReadOnlyDictionary<string, int>? locker)
	{
		var canUpgrade = item.CanUpgrade;
		string next;
		var ready = false;
		if (!canUpgrade)
		{
			next = item.Class >= OdysseyCatalog.MaxGrade ? "Top class" : "Not upgradable";
		}
		else
		{
			var target = item.Class + 1;
			var plan = Plan(item, target, locker);
			var missing = plan.Count(m => m.IsMissing);
			ready = locker is not null && missing == 0;
			var label = $"Class {target.ToString(CultureInfo.InvariantCulture)}: ";
			next = locker is null
				? label + "Ship Locker not read yet"
				: ready
					? label + "ready"
					: label + $"{missing.ToString(CultureInfo.InvariantCulture)} of {plan.Count.ToString(CultureInfo.InvariantCulture)} materials short";
		}

		return new GearRow(item.Id, item.Name, item.Kind == GearKind.Suit ? "Suit" : "Weapon", item.Class,
			ClassText(item.Class), ModsText(item.Mods), isWorn, next, canUpgrade, ready);
	}

	private static List<LoadoutSlotRow> BuildLoadout(OdysseyGear gear, GearLoadout loadout)
	{
		var rows = new List<LoadoutSlotRow>();
		if (gear.Find(loadout.SuitId) is { } suit)
			rows.Add(new LoadoutSlotRow("Suit", suit.Name, ClassText(suit.Class), ModsText(suit.Mods)));
		foreach (var (slot, id) in loadout.Slots)
		{
			if (gear.Find(id) is { } weapon)
				rows.Add(new LoadoutSlotRow(GearNames.Slot(slot), weapon.Name, ClassText(weapon.Class), ModsText(weapon.Mods)));
		}
		return rows;
	}

	private static HashSet<long> WornIds(GearLoadout? loadout) =>
		loadout is null ? [] : [loadout.SuitId, .. loadout.Slots.Values];

	internal static string ClassText(int grade) => "Class " + grade.ToString(CultureInfo.InvariantCulture);

	internal static string ModsText(IReadOnlyList<string> mods) =>
		mods.Count == 0 ? "No modifications" : string.Join(", ", mods.Select(GearNames.Mod));

	private static string NameOr(string name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name;
}
