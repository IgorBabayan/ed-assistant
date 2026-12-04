using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Ships;

/// <summary>One fitted module, ready to show.</summary>
/// <param name="Slot">The game's slot name, "Slot03_Size5".</param>
/// <param name="SlotLabel">"Size 5", "Large", "Utility"; empty for core slots.</param>
/// <param name="Rating">"5A"; empty when the module has none.</param>
/// <param name="Mount">"Gimballed · Medium" for weapons.</param>
/// <param name="Health">0…1.</param>
/// <param name="Blueprint">"Increased Range"; empty when not engineered.</param>
/// <param name="Grade">Engineering grade 1…5; 0 when not engineered.</param>
/// <param name="Experimental">"Mass Manager"; empty when none.</param>
public sealed record ShipModule(
	ModuleGroup Group,
	string Slot,
	string SlotLabel,
	string Name,
	string Rating,
	string Mount,
	bool IsOn,
	double Health,
	long Value,
	string Blueprint,
	int Grade,
	string Experimental,
	string Engineer)
{
	public bool IsEngineered => Grade > 0;
}

/// <summary>
/// The ship the commander flies, from the last Loadout event. Immutable: built once per Loadout,
/// so journal state snapshots share it without copying.
/// </summary>
public sealed class ShipLoadout
{
	private ShipLoadout(LoadoutEvent source, IReadOnlyList<ShipModule> modules)
	{
		Source = source;
		Modules = modules;
	}

	/// <summary>The event as read: written back for EDSY and Coriolis.</summary>
	public LoadoutEvent Source { get; }

	/// <summary>Core, optional, hardpoints, utility; each in outfitting order. Cosmetics are left out.</summary>
	public IReadOnlyList<ShipModule> Modules { get; }

	public long ShipId => Source.ShipId;
	public string Type => Source.Ship;
	public string TypeName => ShipNames.Display(Source.Ship);
	public string Name => Source.ShipName?.Trim() ?? string.Empty;
	public string Ident => Source.ShipIdent?.Trim() ?? string.Empty;
	public long HullValue => Source.HullValue ?? 0;
	public long ModulesValue => Source.ModulesValue ?? 0;
	public long Value => HullValue + ModulesValue;
	public long Rebuy => Source.Rebuy ?? 0;
	public double HullHealth => Source.HullHealth ?? 1;
	public double MaxJumpRange => Source.MaxJumpRange ?? 0;
	public int CargoCapacity => Source.CargoCapacity ?? 0;
	public double UnladenMass => Source.UnladenMass ?? 0;
	public double FuelMain => Source.FuelCapacity?.Main ?? 0;
	public double FuelReserve => Source.FuelCapacity?.Reserve ?? 0;

	public static ShipLoadout From(LoadoutEvent loadout)
	{
		ArgumentNullException.ThrowIfNull(loadout);

		var modules = new List<ShipModule>(loadout.Modules?.Count ?? 0);
		foreach (var module in loadout.Modules ?? [])
		{
			if (ModuleNames.GroupOf(module.Slot) is not { } group || string.IsNullOrWhiteSpace(module.Item))
				continue;

			var name = ModuleNames.Describe(module.Item);
			var engineering = module.Engineering;
			modules.Add(new ShipModule(
				group,
				module.Slot,
				ModuleNames.SlotLabel(module.Slot),
				name.Name,
				name.Rating,
				name.Mount,
				module.On ?? true,
				Math.Clamp(module.Health ?? 1, 0, 1),
				module.Value ?? 0,
				BlueprintName(engineering?.BlueprintName),
				engineering?.Level ?? 0,
				ExperimentalName(engineering),
				engineering?.Engineer?.Trim() ?? string.Empty));
		}

		modules.Sort((a, b) => a.Group != b.Group
			? a.Group.CompareTo(b.Group)
			: ModuleNames.SlotOrder(a.Slot).CompareTo(ModuleNames.SlotOrder(b.Slot)));

		return new ShipLoadout(loadout, modules);
	}

	private static string BlueprintName(string? key)
	{
		if (string.IsNullOrWhiteSpace(key))
			return string.Empty;
		if (EngineeringCatalog.FindBlueprint(key) is { } blueprint)
			return blueprint.Name;

		// "Misc_LightWeight" → "Light Weight": the part after the module prefix, split on capitals
		var name = key[(key.IndexOf('_') + 1)..];
		return string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]) ? " " + c : c.ToString()));
	}

	private static string ExperimentalName(ModuleEngineering? engineering)
	{
		if (engineering is null || string.IsNullOrWhiteSpace(engineering.ExperimentalEffect))
			return string.Empty;
		if (!string.IsNullOrWhiteSpace(engineering.ExperimentalEffectLocalised))
			return engineering.ExperimentalEffectLocalised.Trim();
		return EngineeringCatalog.FindExperimental(engineering.ExperimentalEffect)?.Name ?? engineering.ExperimentalEffect;
	}
}
