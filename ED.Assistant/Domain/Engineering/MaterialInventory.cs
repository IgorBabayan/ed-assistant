using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Engineering;

/// <summary>
/// Material counts kept current through the session: the game writes the Materials event only at
/// login, then reports every change as its own event (collected, traded, crafted...). Immutable:
/// each change makes a new inventory, so journal state snapshots share it without copying.
/// </summary>
public sealed class MaterialInventory
{
	/// <summary>No Materials event read yet: counts are unknown, not zero.</summary>
	public static MaterialInventory Unknown { get; } = new(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), false);

	private readonly Dictionary<string, int> _counts;

	private MaterialInventory(Dictionary<string, int> counts, bool isKnown)
	{
		_counts = counts;
		IsKnown = isKnown;
	}

	public bool IsKnown { get; }

	public IReadOnlyDictionary<string, int> Counts => _counts;

	public int this[string symbol] => _counts.TryGetValue(symbol, out var count) ? count : 0;

	public static MaterialInventory From(MaterialsEvent materials)
	{
		var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		foreach (var item in (materials.Raw ?? []).Concat(materials.Manufactured ?? []).Concat(materials.Encoded ?? []))
		{
			if (!string.IsNullOrWhiteSpace(item.Name) && item.Count > 0)
				counts[item.Name] = counts.GetValueOrDefault(item.Name) + item.Count;
		}
		return new MaterialInventory(counts, true);
	}

	/// <summary>
	/// The inventory after <paramref name="changes"/> (positive collected, negative spent). Counts
	/// stay between 0 and the material's storage cap. Changes before the first Materials event are
	/// ignored: they can't be applied to counts nobody knows.
	/// </summary>
	public MaterialInventory With(params ReadOnlySpan<(string Symbol, int Delta)> changes)
	{
		if (!IsKnown || changes.IsEmpty)
			return this;

		Dictionary<string, int>? counts = null;
		foreach (var (symbol, delta) in changes)
		{
			if (string.IsNullOrWhiteSpace(symbol) || delta == 0)
				continue;

			counts ??= new Dictionary<string, int>(_counts, StringComparer.OrdinalIgnoreCase);
			var count = counts.GetValueOrDefault(symbol) + delta;
			if (EngineeringMaterials.Find(symbol) is { } material)
				count = Math.Min(count, Capacity(material.Grade));
			if (count > 0)
				counts[symbol] = count;
			else
				counts.Remove(symbol);
		}

		return counts is null ? this : new MaterialInventory(counts, true);
	}

	/// <summary>300 / 250 / 200 / 150 / 100 for grade 1…5.</summary>
	public static int Capacity(int grade) => 350 - 50 * Math.Clamp(grade, 1, 5);
}
