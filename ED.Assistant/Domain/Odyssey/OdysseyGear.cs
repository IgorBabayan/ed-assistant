using System.Collections.Immutable;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Odyssey;

/// <summary>A suit or weapon the commander owns.</summary>
/// <param name="Id">SuitID or SuitModuleID.</param>
/// <param name="Name">English: "Maverick", "Karma AR-50".</param>
/// <param name="Mods">Modification symbols ("weapon_stability").</param>
public sealed record GearItem(long Id, GearKind Kind, string Symbol, string Name, int Class, IReadOnlyList<string> Mods)
{
	/// <summary>Pioneer Supplies can take it a class higher.</summary>
	public bool CanUpgrade => Class < OdysseyCatalog.MaxGrade && OdysseyCatalog.IsUpgradable(Kind, Name);
}

/// <summary>The loadout worn: its name, suit and the weapon in each slot.</summary>
public sealed record GearLoadout(long Id, string Name, long SuitId, ImmutableSortedDictionary<string, long> Slots);

/// <summary>
/// The suits and weapons seen in the journals read (bought, sold, upgraded, worn) and the loadout
/// worn now. The journal has no list of everything owned: gear never worn or touched in the days
/// read is not known. Immutable: each change makes a new one, shared by journal state snapshots.
/// </summary>
public sealed class OdysseyGear
{
	public static OdysseyGear Empty { get; } = new(ImmutableDictionary<long, GearItem>.Empty, null);

	private readonly ImmutableDictionary<long, GearItem> _items;

	private OdysseyGear(ImmutableDictionary<long, GearItem> items, GearLoadout? current)
	{
		_items = items;
		Current = current;
	}

	public GearLoadout? Current { get; }

	public IEnumerable<GearItem> Items => _items.Values;

	public int Count => _items.Count;

	public GearItem? Find(long id) => _items.TryGetValue(id, out var item) ? item : null;

	/// <summary>SuitLoadout, SwitchSuitLoadout (both: worn now) and CreateSuitLoadout.</summary>
	public OdysseyGear WithLoadout(SuitLoadoutEvent e, bool isWorn)
	{
		var items = _items;
		if (e.SuitId != 0 && !string.IsNullOrWhiteSpace(e.SuitName))
			items = items.SetItem(e.SuitId, Suit(e.SuitId, e.SuitName, e.SuitNameLocalised, null, e.SuitMods));

		var slots = ImmutableSortedDictionary.CreateBuilder<string, long>(StringComparer.Ordinal);
		foreach (var module in e.Modules ?? [])
		{
			if (module.SuitModuleId == 0 || string.IsNullOrWhiteSpace(module.ModuleName))
				continue;
			items = items.SetItem(module.SuitModuleId,
				Weapon(module.SuitModuleId, module.ModuleName, module.ModuleNameLocalised, module.Class, module.WeaponMods));
			if (!string.IsNullOrWhiteSpace(module.SlotName))
				slots[module.SlotName] = module.SuitModuleId;
		}

		var current = isWorn
			? new GearLoadout(e.LoadoutId, e.LoadoutName ?? string.Empty, e.SuitId, slots.ToImmutable())
			: Current;
		return new OdysseyGear(items, current);
	}

	/// <summary>BuySuit, BuyWeapon, SellSuit, SellWeapon, UpgradeSuit, UpgradeWeapon.</summary>
	public OdysseyGear WithChange(string eventName, GearChangeEvent e)
	{
		switch (eventName)
		{
			case GearChangeEvent.SellSuitEventName when e.SuitId is { } suit:
				return _items.ContainsKey(suit) ? new OdysseyGear(_items.Remove(suit), Current) : this;
			case GearChangeEvent.SellWeaponEventName when e.SuitModuleId is { } weapon:
				return _items.ContainsKey(weapon) ? new OdysseyGear(_items.Remove(weapon), Without(Current, weapon)) : this;
			case GearChangeEvent.BuySuitEventName or GearChangeEvent.UpgradeSuitEventName
				when e.SuitId is { } suit && !string.IsNullOrWhiteSpace(e.Name):
			{
				// An upgrade keeps the mods: the line doesn't list them
				var mods = e.SuitMods ?? (IReadOnlyList<string>?)Find(suit)?.Mods;
				return new OdysseyGear(_items.SetItem(suit, Suit(suit, e.Name, e.NameLocalised, e.Class, mods)), Current);
			}
			case GearChangeEvent.BuyWeaponEventName or GearChangeEvent.UpgradeWeaponEventName
				when e.SuitModuleId is { } weapon && !string.IsNullOrWhiteSpace(e.Name):
			{
				var mods = e.WeaponMods ?? (IReadOnlyList<string>?)Find(weapon)?.Mods;
				var grade = e.Class ?? Find(weapon)?.Class ?? 1;
				return new OdysseyGear(_items.SetItem(weapon, Weapon(weapon, e.Name, e.NameLocalised, grade, mods)), Current);
			}
			default:
				return this;
		}
	}

	/// <summary>LoadoutEquipModule and LoadoutRemoveModule: the worn loadout's slots follow.</summary>
	public OdysseyGear WithModule(string eventName, LoadoutModuleEvent e)
	{
		var items = _items;
		if (eventName == LoadoutModuleEvent.EquipEventName && e.SuitModuleId != 0 && !string.IsNullOrWhiteSpace(e.ModuleName))
		{
			var before = Find(e.SuitModuleId);
			items = items.SetItem(e.SuitModuleId, Weapon(e.SuitModuleId, e.ModuleName, e.ModuleNameLocalised,
				e.Class ?? before?.Class ?? 1, e.WeaponMods ?? before?.Mods));
		}

		var current = Current;
		if (current is not null && current.Id == e.LoadoutId && !string.IsNullOrWhiteSpace(e.SlotName))
		{
			current = current with
			{
				Slots = eventName == LoadoutModuleEvent.EquipEventName
					? current.Slots.SetItem(e.SlotName, e.SuitModuleId)
					: current.Slots.Remove(e.SlotName)
			};
		}

		return new OdysseyGear(items, current);
	}

	private static GearLoadout? Without(GearLoadout? loadout, long weapon)
	{
		if (loadout is null || !loadout.Slots.ContainsValue(weapon))
			return loadout;
		var slots = loadout.Slots;
		foreach (var (slot, id) in loadout.Slots)
		{
			if (id == weapon)
				slots = slots.Remove(slot);
		}
		return loadout with { Slots = slots };
	}

	private static GearItem Suit(long id, string symbol, string? localised, int? grade, IReadOnlyList<string>? mods)
	{
		var (name, parsed) = GearNames.Suit(symbol, localised);
		return new GearItem(id, GearKind.Suit, symbol, name, Grade(grade ?? parsed), mods ?? []);
	}

	private static GearItem Weapon(long id, string symbol, string? localised, int grade, IReadOnlyList<string>? mods) =>
		new(id, GearKind.Weapon, symbol, GearNames.Weapon(symbol, localised), Grade(grade), mods ?? []);

	private static int Grade(int grade) => Math.Clamp(grade, 1, OdysseyCatalog.MaxGrade);
}
