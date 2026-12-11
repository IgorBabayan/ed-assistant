namespace ED.Assistant.Plugins.Explorer.Valuation;

/// <summary>
/// What a planet's data sells for: the community formula (Frontier forums, "Exploration value
/// formulae") with the Odyssey mapping bonus. Same formula as the host's BodyValues.Planet (plugins
/// don't reference the app); a test keeps the two in step. Without the Odyssey bonus it reproduces
/// the wiki's Beyond 3.3 scan value table (<see cref="BodyValueCatalog"/>).
/// </summary>
public static class BodyValueFormula
{
    private const double Q = 0.56591828;

    /// <summary>Mapped with no more probes than the efficiency target.</summary>
    public const double EfficiencyBonus = 1.25;

    /// <param name="massEm">Mass in Earth masses.</param>
    /// <param name="firstDiscoverer">Nobody had discovered it before (Scan WasDiscovered false).</param>
    /// <param name="mapped">Mapped with the detailed surface scanner.</param>
    /// <param name="firstMapped">Nobody had mapped it before (Scan WasMapped false).</param>
    /// <param name="efficient">Mapped within the probe target; ignored when not mapped.</param>
    public static long Planet(string? planetClass, bool terraformable, double massEm, bool firstDiscoverer,
        bool mapped, bool firstMapped, bool efficient = true)
    {
        var k = K(planetClass, terraformable);
        var value = k + k * Q * Math.Pow(Math.Max(0, massEm), 0.2);

        if (mapped)
        {
            value *= firstDiscoverer && firstMapped ? 3.699622554
                : firstMapped ? 8.0956
                : 3.3333333333;

            // Odyssey mapping bonus
            value += Math.Max(value * 0.3, 555);
            if (efficient)
                value *= EfficiencyBonus;
        }

        value = Math.Max(500, value);
        if (firstDiscoverer)
            value *= 2.6;

        return (long)Math.Round(value);
    }

    internal static double K(string? planetClass, bool terraformable)
    {
        if (IsClass(planetClass, "Earthlike body"))
            return 64831 + 116295;
        if (IsClass(planetClass, "Water world"))
            return 64831 + (terraformable ? 116295 : 0);
        if (IsClass(planetClass, "Ammonia world"))
            return 96932;
        if (IsClass(planetClass, "Metal rich body"))
            return 21790 + (terraformable ? 65631 : 0);
        if (IsClass(planetClass, "High metal content body") || IsClass(planetClass, "Sudarsky class II gas giant"))
            return 9654 + (terraformable ? 100677 : 0);
        if (IsClass(planetClass, "Sudarsky class I gas giant"))
            return 1656;
        return 300 + (terraformable ? 93328 : 0);
    }

    internal static bool IsClass(string? planetClass, string name) =>
        string.Equals(planetClass?.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
