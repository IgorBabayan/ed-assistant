namespace ED.Assistant.Domain.Engineering;

public enum MaterialType
{
	Raw,
	Manufactured,
	Encoded
}

/// <summary>A material a material trader deals in.</summary>
/// <param name="Symbol">Journal name: "iron", "fedcorecomposites".</param>
/// <param name="Name">As the game shows it: "Core Dynamics Composites".</param>
/// <param name="Family">The trader's row: "Composite", "Raw material category 4"...</param>
public sealed record EngineeringMaterial(string Symbol, string Name, MaterialType Type, string Family, int Grade);

/// <summary>
/// Raw, manufactured and encoded materials with their trader families. Guardian and Thargoid
/// materials are not here: no trader takes them.
/// </summary>
public static partial class EngineeringMaterials
{
	private static readonly EngineeringMaterial[] Materials = Build();

	private static readonly Dictionary<string, EngineeringMaterial> BySymbol =
		Materials.ToDictionary(m => m.Symbol, StringComparer.OrdinalIgnoreCase);

	public static IReadOnlyList<EngineeringMaterial> All => Materials;

	public static EngineeringMaterial? Find(string? symbol) =>
		symbol is not null && BySymbol.TryGetValue(symbol, out var material) ? material : null;

	/// <summary>The game's name, or the symbol itself for a material it doesn't know.</summary>
	public static string NameOf(string symbol) => Find(symbol)?.Name ?? symbol;
}
