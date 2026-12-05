using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Valuation;
using Material.Icons;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Plugins.Explorer.Services;

/// <summary>
/// Body groups of the Explorer page's filter column, keyed by journal PlanetClass values; except
/// <see cref="ValuablePlanets"/>, the bodies the host's "Valuable planet" announcement is made for.
/// </summary>
public static class ExplorerCategories
{
    public const string All = "All Bodies";
    public const string ValuablePlanets = "Valuable Planets";
    public const string EarthlikeWater = "Earth-like & Water";
    public const string HighMetal = "High Metal Content";
    public const string Rocky = "Rocky Bodies";
    public const string Icy = "Icy Bodies";
    public const string GasGiants = "Gas Giants";

    public static IReadOnlyList<string> Keys { get; } = [All, ValuablePlanets, EarthlikeWater, HighMetal, Rocky, Icy, GasGiants];

    private static readonly Dictionary<string, string[]> Classes = new()
    {
        [EarthlikeWater] = ["Earthlike body", "Water world", "Ammonia world"],
        [HighMetal] = ["High metal content body", "Metal rich body"],
        [Rocky] = ["Rocky body", "Rocky ice body"],
        [Icy] = ["Icy body"],
        [GasGiants] =
        [
            "Sudarsky class I gas giant", "Sudarsky class II gas giant", "Sudarsky class III gas giant",
            "Sudarsky class IV gas giant", "Sudarsky class V gas giant", "Gas giant with ammonia based life",
            "Gas giant with water based life", "Helium rich gas giant", "Helium gas giant", "Water giant"
        ]
    };

    /// <summary>The journal classes of a group; null for <see cref="All"/>, <see cref="ValuablePlanets"/> (and unknown keys).</summary>
    public static IReadOnlyList<string>? ClassesOf(string? category) =>
        category is not null && Classes.TryGetValue(category, out var classes) ? classes : null;

    /// <summary>The group of the bodies worth the "Valuable planet" announcement (ExplorerBody.IsValuable).</summary>
    public static bool IsValuablePlanets(string? category) => category == ValuablePlanets;

    /// <param name="isValuable">The body's ExplorerBody.IsValuable.</param>
    public static bool Contains(string category, string planetClass, bool isValuable) =>
        IsValuablePlanets(category)
            ? isValuable
            : ClassesOf(category) is not { } classes || classes.Contains(planetClass, StringComparer.OrdinalIgnoreCase);

    public static MaterialIconKind Icon(string category) => category switch
    {
        ValuablePlanets => MaterialIconKind.DiamondStone,
        EarthlikeWater => MaterialIconKind.Earth,
        HighMetal => MaterialIconKind.Atom,
        Rocky => MaterialIconKind.Terrain,
        Icy => MaterialIconKind.Snowflake,
        GasGiants => MaterialIconKind.WeatherWindy,
        _ => MaterialIconKind.ViewGridOutline
    };
}

/// <summary>What the Explorer table shows.</summary>
/// <param name="ScanKinds">Scan kinds shown; empty shows nothing, all four show everything.</param>
public sealed record ExplorerFilter(string? Search, string Category, IReadOnlySet<ScanKind> ScanKinds, string Sort);

/// <summary>Filters and sorts unsold bodies in SQL: a long trip can leave thousands of them.</summary>
public static class ExplorerQuery
{
    public const string SortValue = "Value (↓)";
    public const string SortNewest = "Newest";
    public const string SortName = "Name";
    public const string SortType = "Type";

    public static IReadOnlyList<string> Sorts { get; } = [SortValue, SortNewest, SortName, SortType];

    public static IReadOnlyList<ScanKind> AllScanKinds { get; } =
        [ScanKind.FssFirstDiscovery, ScanKind.FssFirstDiscoveryDss, ScanKind.Fss, ScanKind.FssDss];

    public static IQueryable<ExplorerBody> Filter(IQueryable<ExplorerBody> bodies, ExplorerFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            // LIKE is case-insensitive in SQLite; the escape keeps % and _ literal
            var pattern = "%" + filter.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            bodies = bodies.Where(x => EF.Functions.Like(x.BodyName, pattern, "\\"));
        }

        if (ExplorerCategories.IsValuablePlanets(filter.Category))
            bodies = bodies.Where(x => x.IsValuable);
        else if (ExplorerCategories.ClassesOf(filter.Category) is { } classes)
            bodies = bodies.Where(x => classes.Contains(x.PlanetClass));

        if (filter.ScanKinds.Count < AllScanKinds.Count)
        {
            // Same rules as BodyValueCatalog.GetScanKind, written so SQLite can run them
            var fss = filter.ScanKinds.Contains(ScanKind.Fss);
            var fd = filter.ScanKinds.Contains(ScanKind.FssFirstDiscovery);
            var dss = filter.ScanKinds.Contains(ScanKind.FssDss);
            var fdDss = filter.ScanKinds.Contains(ScanKind.FssFirstDiscoveryDss);

            bodies = bodies.Where(x =>
                (fss && !x.IsMapped && x.WasDiscovered) ||
                (fd && !x.IsMapped && !x.WasDiscovered) ||
                (dss && x.IsMapped && (x.WasDiscovered || x.WasMapped)) ||
                (fdDss && x.IsMapped && !x.WasDiscovered && !x.WasMapped));
        }

        return bodies;
    }

    // Id breaks ties so pages never overlap
    public static IQueryable<ExplorerBody> Sort(IQueryable<ExplorerBody> bodies, string? sort) => sort switch
    {
        SortNewest => bodies.OrderByDescending(x => x.DateScanned).ThenByDescending(x => x.Id),
        SortName => bodies.OrderBy(x => x.BodyName).ThenBy(x => x.Id),
        SortType => bodies.OrderBy(x => x.PlanetClass).ThenByDescending(x => x.Value).ThenBy(x => x.Id),
        _ => bodies.OrderByDescending(x => x.Value).ThenBy(x => x.Id)
    };
}
