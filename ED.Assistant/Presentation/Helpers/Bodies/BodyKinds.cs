namespace ED.Assistant.Presentation.Helpers.Bodies;

/// <summary>
/// Kind of a body for its picture: the Tag of an <c>Ellipse.ed-planet</c> (Styles/Pages.axaml picks the colours).
/// The Explorer plugin maps its bodies the same way (its own copy: plugins don't reference the app).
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
    public const string Star = "star";
    public const string Unknown = "unknown";

    /// <param name="planetClass">The journal's PlanetClass, e.g. "High metal content body".</param>
    /// <param name="starType">The journal's StarType: a star when not empty.</param>
    public static string From(string? planetClass, string? starType = null)
    {
        if (!string.IsNullOrWhiteSpace(starType))
            return Star;

        if (string.IsNullOrWhiteSpace(planetClass))
            return Unknown;

        var value = planetClass.Trim();
        return value.ToLowerInvariant() switch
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
}
