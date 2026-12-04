using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Plugins.MarketConnector.Eddn;

/// <summary>Where and when the station data was read, and who read it.</summary>
/// <param name="Horizons">From the journal's LoadGame; null (key left out) when unknown, as EDDN asks.</param>
/// <param name="Odyssey">From LoadGame; null when unknown or the 3.8 client, which has no such key.</param>
public sealed record StationContext(
    string Commander,
    string SystemName,
    string StationName,
    long MarketId,
    Galaxy Galaxy,
    bool? Horizons,
    bool? Odyssey,
    DateTimeOffset Timestamp);

/// <summary>
/// EDDN messages built from CAPI data the way EDMC's eddn plugin builds them (same filters, names
/// and ordering), so listeners see the same data whichever tool sent it.
/// </summary>
public static partial class EddnMessages
{
    public const string SoftwareName = "ED Assistant";
    public const string CommoditySchema = "https://eddn.edcd.io/schemas/commodity/3";
    public const string OutfittingSchema = "https://eddn.edcd.io/schemas/outfitting/2";
    public const string ShipyardSchema = "https://eddn.edcd.io/schemas/shipyard/2";

    /// <summary>Modules sold to every Horizons owner; other SKUs (pre-order extras...) aren't station stock.</summary>
    internal const string HorizonsSku = "ELITE_HORIZONS_V_PLANETARY_LANDINGS";

    [GeneratedRegex("^Hpt_|^Int_|Armour_", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModuleName();

    /// <summary>commodity/3 from CAPI /market; null when nothing there is tradeable.</summary>
    public static JsonObject? Commodity(JsonObject market, StationContext station, string softwareVersion)
    {
        var commodities = new List<JsonObject>();
        foreach (var node in Values(market["commodities"]))
        {
            if (node is not JsonObject c || Text(c["name"]) is not { Length: > 0 } name)
                continue;
            // Not sold on markets (limpets' drones, mission cargo...) or illegal here
            if (Text(c["categoryname"]) == "NonMarketable" || Text(c["legality"]) is { Length: > 0 })
                continue;
            if (Number(c["meanPrice"]) is not { } mean || Number(c["buyPrice"]) is not { } buy ||
                Number(c["stock"]) is not { } stock || Number(c["sellPrice"]) is not { } sell ||
                Number(c["demand"]) is not { } demand)
                continue;

            var commodity = new JsonObject
            {
                ["name"] = name.ToLowerInvariant(),
                ["meanPrice"] = mean,
                ["buyPrice"] = buy,
                ["stock"] = stock,
                ["stockBracket"] = Bracket(c["stockBracket"]),
                ["sellPrice"] = sell,
                ["demand"] = demand,
                ["demandBracket"] = Bracket(c["demandBracket"])
            };
            if (c["statusFlags"] is JsonArray { Count: > 0 } flags)
                commodity["statusFlags"] = flags.DeepClone();
            commodities.Add(commodity);
        }

        if (commodities.Count == 0)
            return null;

        commodities.Sort((a, b) => string.CompareOrdinal((string?)a["name"], (string?)b["name"]));
        var message = Message(station);
        message["commodities"] = new JsonArray([.. commodities]);

        var economies = Values(market["economies"])
            .OfType<JsonObject>()
            .Where(e => Text(e["name"]) is { Length: > 0 })
            .Select(e => new { Name = Text(e["name"])!, Proportion = Decimal(e["proportion"]) ?? 0 })
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .Select(JsonNode (e) => new JsonObject { ["name"] = e.Name, ["proportion"] = e.Proportion })
            .ToArray();
        if (economies.Length > 0)
            message["economies"] = new JsonArray(economies);

        var prohibited = Values(market["prohibited"])
            .Select(Text)
            .OfType<string>()
            .Where(p => p.Length > 0)
            .Order(StringComparer.Ordinal)
            .Select(JsonNode (p) => JsonValue.Create(p))
            .ToArray();
        if (prohibited.Length > 0)
            message["prohibited"] = new JsonArray(prohibited);

        return Envelope(CommoditySchema, station, "market", softwareVersion, message);
    }

    /// <summary>outfitting/2 from CAPI /shipyard ("modules"); null when the station sells none.</summary>
    public static JsonObject? Outfitting(JsonObject shipyard, StationContext station, string softwareVersion)
    {
        var modules = Values(shipyard["modules"])
            .OfType<JsonObject>()
            .Select(m => (Name: Text(m["name"]), Sku: Text(m["sku"])))
            .Where(m => m.Name is { Length: > 0 } && ModuleName().IsMatch(m.Name)
                        && m.Sku is null or HorizonsSku
                        && m.Name != "Int_PlanetApproachSuite")
            .Select(m => ModuleName().Replace(m.Name!.ToLowerInvariant(), Capitalize))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(JsonNode (m) => JsonValue.Create(m))
            .ToArray();
        if (modules.Length == 0)
            return null;

        var message = Message(station);
        message["modules"] = new JsonArray(modules);
        return Envelope(OutfittingSchema, station, "shipyard", softwareVersion, message);
    }

    /// <summary>shipyard/2 from CAPI /shipyard ("ships": for sale and listed but unavailable); null when none.</summary>
    public static JsonObject? Shipyard(JsonObject shipyard, StationContext station, string softwareVersion)
    {
        if (shipyard["ships"] is not JsonObject ships)
            return null;

        var names = Values(ships["shipyard_list"]).Concat(Values(ships["unavailable_list"]))
            .OfType<JsonObject>()
            .Select(s => Text(s["name"]))
            .OfType<string>()
            .Where(n => n.Length > 0)
            .Select(n => n.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(JsonNode (n) => JsonValue.Create(n))
            .ToArray();
        if (names.Length == 0)
            return null;

        var message = Message(station);
        message["ships"] = new JsonArray(names);
        return Envelope(ShipyardSchema, station, "shipyard", softwareVersion, message);
    }

    /// <summary>"CAPI-Live-market", "CAPI-Legacy-shipyard"...: EDDN's required gameversion for CAPI data.</summary>
    public static string GameVersion(Galaxy galaxy, string endpoint) => $"CAPI-{galaxy}-{endpoint}";

    private static JsonObject Envelope(string schema, StationContext station, string endpoint, string softwareVersion, JsonObject message) => new()
    {
        ["$schemaRef"] = schema,
        ["header"] = new JsonObject
        {
            ["uploaderID"] = station.Commander,
            ["softwareName"] = SoftwareName,
            ["softwareVersion"] = softwareVersion,
            ["gameversion"] = GameVersion(station.Galaxy, endpoint),
            ["gamebuild"] = ""
        },
        ["message"] = message
    };

    private static JsonObject Message(StationContext station)
    {
        var message = new JsonObject
        {
            ["systemName"] = station.SystemName,
            ["stationName"] = station.StationName,
            ["marketId"] = station.MarketId,
            ["timestamp"] = station.Timestamp.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)
        };
        if (station.Horizons is { } horizons)
            message["horizons"] = horizons;
        if (station.Odyssey is { } odyssey)
            message["odyssey"] = odyssey;
        return message;
    }

    private static string Capitalize(Match match) =>
        char.ToUpperInvariant(match.Value[0]) + match.Value[1..];

    /// <summary>CAPI sends some lists as objects keyed by id, and empty ones as [].</summary>
    private static IEnumerable<JsonNode?> Values(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Select(p => p.Value),
        JsonArray array => array,
        _ => []
    };

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>Whole credits/tons; CAPI sometimes sends 123.0 (EDMC truncates with int()).</summary>
    private static long? Number(JsonNode? node)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
            return null;
        if (value.TryGetValue<long>(out var whole))
            return whole;
        return value.TryGetValue<double>(out var real) && double.IsFinite(real) ? (long)real : null;
    }

    private static decimal? Decimal(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<decimal>(out var d) ? d : null;

    /// <summary>0-3, or "" when CAPI has no bracket (the schema allows both).</summary>
    private static JsonNode Bracket(JsonNode? node) => Number(node) is { } n ? JsonValue.Create(n) : JsonValue.Create("");
}
