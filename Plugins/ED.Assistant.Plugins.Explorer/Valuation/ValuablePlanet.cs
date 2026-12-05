using ED.Assistant.Plugins.Explorer.Data;

namespace ED.Assistant.Plugins.Explorer.Valuation;

/// <summary>
/// The rule of the host's "Valuable planet" voice announcement (BodyValues.IsNotableKind and
/// BodyValues.NotableValue): an Earth-like, water or ammonia world, any terraformable planet, or a
/// planet worth <see cref="NotableValue"/> or more once mapped. Same formula as the host's
/// (plugins don't reference the app); a test keeps the two in step.
/// </summary>
public static class ValuablePlanet
{
    /// <summary>A planet worth this much mapped is valuable whatever its kind.</summary>
    public const long NotableValue = 1_000_000;

    private const double Q = 0.56591828;

    /// <summary>Flags as the Scan event left them; a missing mass counts as 0, as in the host.</summary>
    public static bool Is(ExplorerBody body) =>
        Is(body.PlanetClass, body.IsTerraformable, body.MassEm ?? 0, firstDiscoverer: !body.WasDiscovered,
            firstMapped: !body.WasMapped);

    public static bool Is(string? planetClass, bool terraformable, double massEm, bool firstDiscoverer, bool firstMapped) =>
        IsNotableKind(planetClass, terraformable) ||
        MappedValue(planetClass, terraformable, massEm, firstDiscoverer, firstMapped) >= NotableValue;

    /// <summary>The kinds explorers look for: valuable at any value.</summary>
    public static bool IsNotableKind(string? planetClass, bool terraformable) =>
        terraformable || IsClass(planetClass, "Earthlike body") || IsClass(planetClass, "Water world") ||
        IsClass(planetClass, "Ammonia world");

    /// <summary>
    /// What the planet's data sells for once mapped efficiently (the community formula with the
    /// Odyssey mapping and efficiency bonuses), as the host's BodyValues.Planet with mapped: true.
    /// </summary>
    public static long MappedValue(string? planetClass, bool terraformable, double massEm, bool firstDiscoverer,
        bool firstMapped)
    {
        var k = K(planetClass, terraformable);
        var mapping = firstDiscoverer && firstMapped ? 3.699622554
            : firstMapped ? 8.0956
            : 3.3333333333;

        var value = (k + k * Q * Math.Pow(Math.Max(0, massEm), 0.2)) * mapping;
        value += Math.Max(value * 0.3, 555);
        value *= 1.25;

        value = Math.Max(500, value);
        if (firstDiscoverer)
            value *= 2.6;

        return (long)Math.Round(value);
    }

    private static double K(string? planetClass, bool terraformable)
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

    private static bool IsClass(string? planetClass, string name) =>
        string.Equals(planetClass?.Trim(), name, StringComparison.OrdinalIgnoreCase);
}
