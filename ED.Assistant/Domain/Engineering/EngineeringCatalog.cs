namespace ED.Assistant.Domain.Engineering;

/// <param name="Symbol">Journal name of the material.</param>
public readonly record struct Ingredient(string Symbol, int Count);

/// <summary>A ship module blueprint: one recipe per grade, grade 1 first.</summary>
/// <param name="Key">The game's name: "FSD_LongRange".</param>
/// <param name="Name">"Increased range".</param>
public sealed record Blueprint(string Key, string Name, IReadOnlyList<IReadOnlyList<Ingredient>> Grades)
{
	public int MaxGrade => Grades.Count;

	/// <summary>The recipe of one roll at <paramref name="grade"/> (1-based).</summary>
	public IReadOnlyList<Ingredient> Recipe(int grade) => Grades[Math.Clamp(grade, 1, MaxGrade) - 1];
}

/// <summary>An experimental effect, applied once.</summary>
/// <param name="Key">The game's name: "special_fsd_heavy".</param>
public sealed record Experimental(string Key, string Name, string Description, IReadOnlyList<Ingredient> Ingredients);

/// <summary>A module that can be engineered, with its blueprints and experimental effects.</summary>
public sealed record EngineeringModule(string Name, IReadOnlyList<string> BlueprintKeys, IReadOnlyList<string> ExperimentalKeys);

/// <summary>
/// Ship engineering: modules, blueprints and experimental effects, generated from EDCD
/// coriolis-data by tools/generate-engineering-catalog.py. Built once, on first use.
/// </summary>
public static partial class EngineeringCatalog
{
	private static readonly Lazy<Data> Loaded = new(() => new Data(BuildModules(), BuildBlueprints(), BuildExperimentals()));

	/// <summary>Modules by name.</summary>
	public static IReadOnlyList<EngineeringModule> Modules => Loaded.Value.Modules;

	public static Blueprint? FindBlueprint(string? key) =>
		key is not null && Loaded.Value.Blueprints.TryGetValue(key, out var blueprint) ? blueprint : null;

	public static Experimental? FindExperimental(string? key) =>
		key is not null && Loaded.Value.Experimentals.TryGetValue(key, out var experimental) ? experimental : null;

	public static EngineeringModule? FindModule(string? name) =>
		name is not null ? Loaded.Value.Modules.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.Ordinal)) : null;

	private sealed class Data(EngineeringModule[] modules, Blueprint[] blueprints, Experimental[] experimentals)
	{
		public IReadOnlyList<EngineeringModule> Modules { get; } = modules;

		public Dictionary<string, Blueprint> Blueprints { get; } =
			blueprints.ToDictionary(b => b.Key, StringComparer.Ordinal);

		public Dictionary<string, Experimental> Experimentals { get; } =
			experimentals.ToDictionary(e => e.Key, StringComparer.Ordinal);
	}
}
