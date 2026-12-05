using System.Globalization;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Valuation;
using Material.Icons;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

public sealed class ExplorerItemViewModel
{
    // Journal PlanetClass values
    private const string EarthlikeClass = "Earthlike body";
    private const string WaterWorldClass = "Water world";
    private const string AmmoniaWorldClass = "Ammonia world";

    /// <summary>Position in the whole filtered list (not just the page).</summary>
    public int Number { get; init; }
    public string Body { get; init; } = string.Empty;
    public string Scanned { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Scan { get; init; } = string.Empty;
    public string ScanTip { get; init; } = string.Empty;
    public string Value { get; init; } = "—";
    public bool IsFirstDiscovery { get; init; }
    public bool IsEarthlike { get; init; }
    public bool IsWaterWorld { get; init; }
    public bool IsAmmoniaWorld { get; init; }

    /// <summary>Worth the "Valuable planet" announcement (ExplorerBody.IsValuable): value in yellow.</summary>
    public bool IsValuable { get; init; }

    /// <summary>Picture of the body: the Tag of the host's Ellipse.ed-planet.</summary>
    public string Kind { get; init; } = BodyKinds.Unknown;
    public MaterialIconKind KindIcon { get; init; } = MaterialIconKind.HelpCircleOutline;

    /// <summary>The most valuable unsold body: crowned.</summary>
    public bool IsTop { get; init; }

    public static ExplorerItemViewModel From(ExplorerBody body) => From(body, 0, false);

    public static ExplorerItemViewModel From(ExplorerBody body, int number, bool isTop)
    {
        var kind = BodyValueCatalog.GetScanKind(body);
        var inefficient = body.IsMapped && !body.IsEfficientMapping;
        var bodyKind = BodyKinds.From(body.PlanetClass);

        return new ExplorerItemViewModel
        {
            Number = number,
            Body = body.BodyName,
            // SQLite returns Kind=Unspecified; journal timestamps are UTC
            Scanned = DateTime.SpecifyKind(body.DateScanned, DateTimeKind.Utc)
                .ToLocalTime()
                .ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            Type = BodyValueCatalog.DisplayName(body),
            Scan = ScanText(kind) + (inefficient ? "*" : string.Empty),
            ScanTip = inefficient
                ? BodyValueCatalog.Describe(kind) + " (mapped without the efficiency bonus)"
                : BodyValueCatalog.Describe(kind),
            Value = Formatting.Credits(body.Value),
            IsFirstDiscovery = !body.WasDiscovered,
            IsEarthlike = string.Equals(body.PlanetClass, EarthlikeClass, StringComparison.OrdinalIgnoreCase),
            IsWaterWorld = string.Equals(body.PlanetClass, WaterWorldClass, StringComparison.OrdinalIgnoreCase),
            IsAmmoniaWorld = string.Equals(body.PlanetClass, AmmoniaWorldClass, StringComparison.OrdinalIgnoreCase),
            IsValuable = body.IsValuable,
            Kind = bodyKind,
            KindIcon = BodyKinds.Glyph(bodyKind),
            IsTop = isTop
        };
    }

    /// <summary>"FSS + FD + DSS": the catalog label with room to read it.</summary>
    public static string ScanText(ScanKind kind) => BodyValueCatalog.Label(kind).Replace("+", " + ", StringComparison.Ordinal);
}
