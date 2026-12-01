using Material.Icons;

namespace ED.Assistant.Plugins.Explorer.Valuation;

/// <summary>
/// Kind of a body: the Tag of the host's <c>Ellipse.ed-planet</c> (its picture) and the glyph of the Type column.
/// Same keys as the host's BodyKinds (plugins don't reference the app).
/// </summary>
public static class BodyKinds
{
    public const string Earthlike = "earthlike";
    public const string Water = "water";
    public const string Ammonia = "ammonia";
    public const string HighMetal = "hmc";
    public const string MetalRich = "metal";
    public const string Rocky = "rocky";
    public const string RockyIce = "rockyice";
    public const string Icy = "icy";
    public const string GasGiant = "gas";
    public const string WaterGiant = "gaswater";
    public const string Unknown = "unknown";

    /// <param name="planetClass">The journal's PlanetClass, e.g. "High metal content body".</param>
    public static string From(string? planetClass)
    {
        if (string.IsNullOrWhiteSpace(planetClass))
            return Unknown;

        return planetClass.Trim().ToLowerInvariant() switch
        {
            "earthlike body" => Earthlike,
            "water world" => Water,
            "ammonia world" => Ammonia,
            "high metal content body" => HighMetal,
            "metal rich body" => MetalRich,
            "rocky body" => Rocky,
            "rocky ice body" => RockyIce,
            "icy body" => Icy,
            "water giant" => WaterGiant,
            var other when other.Contains("water based life", StringComparison.Ordinal) => WaterGiant,
            var other when other.Contains("gas giant", StringComparison.Ordinal) => GasGiant,
            _ => Unknown
        };
    }

    public static MaterialIconKind Glyph(string kind) => kind switch
    {
        Earthlike => MaterialIconKind.Earth,
        Water => MaterialIconKind.Water,
        Ammonia => MaterialIconKind.FlaskOutline,
        HighMetal => MaterialIconKind.Atom,
        MetalRich => MaterialIconKind.Gold,
        Rocky or RockyIce => MaterialIconKind.Terrain,
        Icy => MaterialIconKind.Snowflake,
        GasGiant or WaterGiant => MaterialIconKind.WeatherWindy,
        _ => MaterialIconKind.HelpCircleOutline
    };
}
