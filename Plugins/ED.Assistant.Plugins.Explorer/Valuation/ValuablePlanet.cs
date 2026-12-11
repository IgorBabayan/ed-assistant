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
    /// What the planet's data sells for once mapped efficiently, as the host's BodyValues.Planet
    /// with mapped: true.
    /// </summary>
    public static long MappedValue(string? planetClass, bool terraformable, double massEm, bool firstDiscoverer,
        bool firstMapped) =>
        BodyValueFormula.Planet(planetClass, terraformable, massEm, firstDiscoverer, mapped: true, firstMapped);

    private static bool IsClass(string? planetClass, string name) => BodyValueFormula.IsClass(planetClass, name);
}
