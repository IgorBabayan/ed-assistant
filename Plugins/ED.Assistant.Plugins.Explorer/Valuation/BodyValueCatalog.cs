using ED.Assistant.Plugins.Explorer.Data;

namespace ED.Assistant.Plugins.Explorer.Valuation;

public enum ScanKind
{
    /// <summary>FSS, not first discoverer.</summary>
    Fss,
    /// <summary>FSS and first discoverer.</summary>
    FssFirstDiscovery,
    /// <summary>FSS + DSS with efficiency bonus, neither first discovered nor first mapped.</summary>
    FssDss,
    /// <summary>FSS + DSS with efficiency bonus, first discovered and first mapped.</summary>
    FssFirstDiscoveryDss
}

/// <summary>
/// A row of the wiki's scan value table (Beyond 3.3, median mass). Used for names and as the mass
/// of a body whose Scan had none; values come from <see cref="BodyValueFormula"/>, which adds the
/// Odyssey mapping bonus, the first-mapped bonus and the body's own mass.
/// </summary>
/// <param name="PlanetClass">The journal's PlanetClass value.</param>
public sealed record BodyValue(string PlanetClass, string DisplayName, bool IsTerraformable, double MedianMass,
    long Fss, long FssFirstDiscovery, long FssDss, long FssFirstDiscoveryDss);

public static class BodyValueCatalog
{
    private static readonly BodyValue[] Values =
    [
        new("Ammonia world", "Ammonia World", false, 0.43914, 143_463, 373_004, 597_762, 1_724_965),
        new("Earthlike body", "Earth-like World", false, 0.498039, 270_290, 702_753, 1_126_206, 3_249_900),
        new("Water world", "Water World", false, 0.780638, 99_747, 259_343, 415_613, 1_199_337),
        new("Water world", "Water World", true, 0.453011, 268_616, 698_400, 1_119_231, 3_229_773),
        new("High metal content body", "High Metal Content Planet", false, 0.344919, 14_070, 36_581, 58_624, 169_171),
        new("High metal content body", "High Metal Content Planet", true, 0.466929, 163_948, 426_264, 683_116, 1_971_272),
        new("Icy body", "Icy Body", false, 0.01854, 500, 1_300, 1_569, 4_527),
        new("Metal rich body", "Metal Rich Body", false, 0.323933, 31_632, 82_244, 131_802, 380_341),
        new("Rocky body", "Rocky Body", false, 0.003359, 500, 1_300, 1_476, 4_260),
        new("Rocky body", "Rocky Body", true, 0.142312, 129_504, 336_711, 539_601, 1_557_130),
        new("Rocky ice body", "Rocky Ice Body", false, 0.180686, 500, 1_300, 1_752, 5_057),
        new("Sudarsky class I gas giant", "Class I Gas Giant", false, 69.551636, 3_845, 9_997, 16_021, 46_233),
        new("Sudarsky class II gas giant", "Class II Gas Giant", false, 476.240875, 28_405, 73_853, 118_354, 341_536),
        new("Sudarsky class III gas giant", "Class III Gas Giant", false, 1148.921509, 995, 2_587, 4_145, 11_963),
        new("Sudarsky class IV gas giant", "Class IV Gas Giant", false, 2615.635376, 1_119, 2_910, 4_663, 13_457),
        new("Sudarsky class V gas giant", "Class V Gas Giant", false, 925.575806, 966, 2_510, 4_023, 11_609),
        new("Gas giant with ammonia based life", "Gas Giant with Ammonia-based Life", false, 170.455071, 774, 2_014, 3_227, 9_312),
        new("Gas giant with water based life", "Gas Giant with Water-based Life", false, 477.001832, 883, 2_295, 3_679, 10_616),
        new("Helium rich gas giant", "Helium-Rich Gas Giant", false, 550.141846, 900, 2_339, 3_749, 10_818),
        new("Water giant", "Water Giant", false, 47.163769, 667, 1_734, 2_779, 8_019)
    ];

    private static readonly Dictionary<string, BodyValue> ByKey =
        Values.ToDictionary(v => Key(v.PlanetClass, v.IsTerraformable), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Exact (class, terraformable) row first; a terraformable body of a class that has no
    /// terraformable row falls back to the non-terraformable one.
    /// </summary>
    public static bool TryGet(string planetClass, bool isTerraformable, out BodyValue value) =>
        ByKey.TryGetValue(Key(planetClass, isTerraformable), out value!) ||
        ByKey.TryGetValue(Key(planetClass, false), out value!);

    public static ScanKind GetScanKind(ExplorerBody body)
    {
        var firstDiscovery = !body.WasDiscovered;
        var firstMapped = !body.WasMapped;

        if (!body.IsMapped)
            return firstDiscovery ? ScanKind.FssFirstDiscovery : ScanKind.Fss;

        // No "first mapped only" kind: it's listed as FSS+DSS, but valued with the first-mapped bonus
        return firstDiscovery && firstMapped ? ScanKind.FssFirstDiscoveryDss : ScanKind.FssDss;
    }

    public static long Calculate(ExplorerBody body) =>
        Calculate(body.PlanetClass, body.IsTerraformable, body.MassEm, body.WasDiscovered, body.WasMapped,
            body.IsMapped, body.IsEfficientMapping);

    /// <summary>
    /// The body's value with its own mass (the class's median mass when the Scan had none);
    /// 0 for a class the catalog doesn't list.
    /// </summary>
    public static long Calculate(string planetClass, bool isTerraformable, double? massEm, bool wasDiscovered,
        bool wasMapped, bool isMapped, bool isEfficientMapping)
    {
        if (!TryGet(planetClass, isTerraformable, out var rule))
            return 0;

        return BodyValueFormula.Planet(planetClass, isTerraformable, massEm ?? rule.MedianMass,
            firstDiscoverer: !wasDiscovered, mapped: isMapped, firstMapped: !wasMapped,
            efficient: isEfficientMapping);
    }

    public static string Label(ScanKind kind) => kind switch
    {
        ScanKind.Fss => "FSS",
        ScanKind.FssFirstDiscovery => "FSS+FD",
        ScanKind.FssDss => "FSS+DSS",
        _ => "FSS+FD+DSS"
    };

    public static string Describe(ScanKind kind) => kind switch
    {
        ScanKind.Fss => "Scanned, not first discovered",
        ScanKind.FssFirstDiscovery => "Scanned, first discovered",
        ScanKind.FssDss => "Scanned and mapped, not first discovered/mapped",
        _ => "Scanned and mapped, first discovered and first mapped"
    };

    /// <summary>
    /// <see cref="Describe(ScanKind)"/> for the body: FSS+DSS says when the commander was the first
    /// to map it, as that's valued with the first-mapped bonus.
    /// </summary>
    public static string Describe(ExplorerBody body)
    {
        var kind = GetScanKind(body);
        return kind == ScanKind.FssDss && !body.WasMapped
            ? "Scanned and mapped, first mapped (not first discovered)"
            : Describe(kind);
    }

    public static string DisplayName(ExplorerBody body)
    {
        if (!TryGet(body.PlanetClass, body.IsTerraformable, out var rule))
            return body.PlanetClass;

        return rule.IsTerraformable ? $"{rule.DisplayName} (TF)" : rule.DisplayName;
    }

    private static string Key(string planetClass, bool isTerraformable) =>
        isTerraformable ? planetClass + "|tf" : planetClass;
}
