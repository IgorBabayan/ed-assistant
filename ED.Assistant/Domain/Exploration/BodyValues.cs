namespace ED.Assistant.Domain.Exploration;

/// <summary>
/// What a planet's exploration data sells for: the community formula (MattG, as used by EDMC and
/// EDDiscovery) for the post-3.3 payouts, with the Odyssey mapping bonus. Estimates, within a few
/// percent of Universal Cartographics.
/// </summary>
public static class BodyValues
{
	/// <summary>A planet worth this much mapped is announced whatever its kind.</summary>
	public const long NotableValue = 1_000_000;

	private const double Q = 0.56591828;

	/// <summary>
	/// The value of a planet's data. <paramref name="mapped"/>: with a detailed surface scan (DSS),
	/// done efficiently (probes within the target), as explorers usually do.
	/// </summary>
	/// <param name="massEm">Mass in Earth masses.</param>
	/// <param name="firstDiscoverer">Nobody had discovered it before (Scan WasDiscovered false).</param>
	/// <param name="firstMapped">Nobody had mapped it before (Scan WasMapped false).</param>
	public static long Planet(string? planetClass, bool terraformable, double massEm,
		bool firstDiscoverer, bool mapped, bool firstMapped)
	{
		var k = K(planetClass, terraformable);
		var mapping = !mapped ? 1.0
			: firstDiscoverer && firstMapped ? 3.699622554
			: firstMapped ? 8.0956
			: 3.3333333333;

		var value = (k + k * Q * Math.Pow(Math.Max(0, massEm), 0.2)) * mapping;
		if (mapped)
		{
			value += Math.Max(value * 0.3, 555);
			// Efficiency bonus: mapped with no more probes than the target
			value *= 1.25;
		}

		value = Math.Max(500, value);
		if (firstDiscoverer)
			value *= 2.6;

		return (long)Math.Round(value);
	}

	/// <summary>"Terraformable" and "Terraforming" both earn the terraforming bonus.</summary>
	public static bool IsTerraformable(string? terraformState) =>
		!string.IsNullOrWhiteSpace(terraformState) &&
		terraformState.StartsWith("Terraform", StringComparison.OrdinalIgnoreCase) &&
		!terraformState.Equals("Terraformed", StringComparison.OrdinalIgnoreCase);

	/// <summary>The kinds explorers look for: worth announcing at any value.</summary>
	public static bool IsNotableKind(string? planetClass, bool terraformable) =>
		terraformable || Is(planetClass, "Earthlike body") || Is(planetClass, "Water world") || Is(planetClass, "Ammonia world");

	/// <summary>"Earth-like world", "Terraformable water world", "Class II gas giant".</summary>
	public static string KindName(string? planetClass, bool terraformable)
	{
		var name = planetClass?.Trim().ToLowerInvariant() switch
		{
			"earthlike body" => "Earth-like world",
			"water world" => "water world",
			"ammonia world" => "ammonia world",
			"high metal content body" => "high metal content world",
			"metal rich body" => "metal-rich world",
			"rocky body" => "rocky world",
			"rocky ice body" => "rocky ice world",
			"icy body" => "icy world",
			"sudarsky class i gas giant" => "class I gas giant",
			"sudarsky class ii gas giant" => "class II gas giant",
			"sudarsky class iii gas giant" => "class III gas giant",
			"sudarsky class iv gas giant" => "class IV gas giant",
			"sudarsky class v gas giant" => "class V gas giant",
			"gas giant with water based life" => "gas giant with water-based life",
			"gas giant with ammonia based life" => "gas giant with ammonia-based life",
			null or "" => "planet",
			var other => other
		};

		// An Earth-like world is always terraformable: saying so adds nothing
		if (terraformable && !Is(planetClass, "Earthlike body"))
			return "Terraformable " + name;
		return char.ToUpperInvariant(name[0]) + name[1..];
	}

	private static double K(string? planetClass, bool terraformable)
	{
		if (Is(planetClass, "Earthlike body"))
			return 64831 + 116295;
		if (Is(planetClass, "Water world"))
			return 64831 + (terraformable ? 116295 : 0);
		if (Is(planetClass, "Ammonia world"))
			return 96932;
		if (Is(planetClass, "Metal rich body"))
			return 21790 + (terraformable ? 65631 : 0);
		if (Is(planetClass, "High metal content body") || Is(planetClass, "Sudarsky class II gas giant"))
			return 9654 + (terraformable ? 100677 : 0);
		if (Is(planetClass, "Sudarsky class I gas giant"))
			return 1656;
		return 300 + (terraformable ? 93328 : 0);
	}

	private static bool Is(string? planetClass, string name) =>
		string.Equals(planetClass?.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
