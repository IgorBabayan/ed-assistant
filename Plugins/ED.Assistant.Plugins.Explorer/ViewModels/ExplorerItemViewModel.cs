using System.Globalization;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Valuation;
using Material.Icons;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

public sealed class ExplorerItemViewModel
{
    /// <summary>A value of at least this many credits is shown in yellow.</summary>
    public const long HighValue = 1_000_000;

    /// <summary>A value above this many credits is shown in green.</summary>
    public const long VeryHighValue = 1_500_000;

    /// <summary>Position in the whole filtered list (not just the page).</summary>
    public int Number { get; init; }
    public string Body { get; init; } = string.Empty;
    public string Scanned { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Scan { get; init; } = string.Empty;
    public string ScanTip { get; init; } = string.Empty;
    public string Value { get; init; } = "—";
    public bool IsFirstDiscovery { get; init; }

    /// <summary>Worth <see cref="HighValue"/> to <see cref="VeryHighValue"/>: value in yellow.</summary>
    public bool IsHighValue { get; init; }

    /// <summary>Worth more than <see cref="VeryHighValue"/>: value in green.</summary>
    public bool IsVeryHighValue { get; init; }

    /// <summary>Picture of the body: the Tag of the host's Ellipse.ed-planet.</summary>
    public string Kind { get; init; } = BodyKinds.Unknown;
    public MaterialIconKind KindIcon { get; init; } = MaterialIconKind.HelpCircleOutline;

    /// <summary>The most valuable unsold body: crowned.</summary>
    public bool IsTop { get; init; }

    /// <summary>
    /// A valuable planet (ExplorerBody.IsValuable) found this session and not mapped with the DSS yet:
    /// marked "NEW" next to its name, whether or not someone discovered or mapped it before. Mapping it,
    /// or loading the game again, hides the mark. See <see cref="IsNewValuable"/>.
    /// </summary>
    public bool IsNew { get; init; }

    public static ExplorerItemViewModel From(ExplorerBody body) => From(body, 0, false);

    /// <param name="sessionStart">The latest LoadGame (UTC); null: no planet is new.</param>
    public static ExplorerItemViewModel From(ExplorerBody body, int number, bool isTop, DateTime? sessionStart = null)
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
                ? BodyValueCatalog.Describe(body) + " (mapped without the efficiency bonus)"
                : BodyValueCatalog.Describe(body),
            Value = Formatting.Credits(body.Value),
            IsFirstDiscovery = !body.WasDiscovered,
            IsHighValue = IsHigh(body.Value),
            IsVeryHighValue = IsVeryHigh(body.Value),
            Kind = bodyKind,
            KindIcon = BodyKinds.Glyph(bodyKind),
            IsTop = isTop,
            IsNew = IsNewValuable(body, sessionStart)
        };
    }

    /// <summary>
    /// Valuable, not mapped by the commander yet (ExplorerBody.IsMapped: SAAScanComplete) and scanned since
    /// <paramref name="sessionStart"/>, the latest LoadGame.
    /// </summary>
    public static bool IsNewValuable(ExplorerBody body, DateTime? sessionStart) =>
        body.IsValuable && !body.IsMapped && sessionStart is { } start && body.DateScanned >= start;

    /// <summary>Yellow: from <see cref="HighValue"/> up to <see cref="VeryHighValue"/>, both included.</summary>
    public static bool IsHigh(long value) => value is >= HighValue and <= VeryHighValue;

    /// <summary>Green: more than <see cref="VeryHighValue"/>.</summary>
    public static bool IsVeryHigh(long value) => value > VeryHighValue;

    /// <summary>"FSS + FD + DSS": the catalog label with room to read it.</summary>
    public static string ScanText(ScanKind kind) => BodyValueCatalog.Label(kind).Replace("+", " + ", StringComparison.Ordinal);
}
