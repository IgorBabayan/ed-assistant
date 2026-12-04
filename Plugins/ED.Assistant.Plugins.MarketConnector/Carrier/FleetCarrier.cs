using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Carrier;

public sealed record CarrierCargo(string Name, int Tons, long Value, bool IsStolen, bool IsMission);

public sealed record CarrierOrder(string Name, bool IsSale, int Tons, int Price, int Outstanding);

/// <summary>The commander's fleet carrier as Frontier's Companion API (/fleetcarrier) describes it.</summary>
public sealed record FleetCarrier
{
    public string Name { get; init; } = string.Empty;
    public string Callsign { get; init; } = string.Empty;
    public string System { get; init; } = string.Empty;

    /// <summary>"normalOperation", "pendingDecommission"…: shown as written.</summary>
    public string State { get; init; } = string.Empty;
    public string DockingAccess { get; init; } = string.Empty;

    /// <summary>Tritium in the tank, 0…1000 t.</summary>
    public int Fuel { get; init; }

    public long Balance { get; init; }
    public long Reserved { get; init; }
    public long Available => Math.Max(0, Balance - Reserved);

    public int FreeSpace { get; init; }
    public int CargoTons => Cargo.Sum(c => c.Tons);
    public int ShipPacks { get; init; }
    public int ModulePacks { get; init; }

    /// <summary>One line per commodity, most tons first.</summary>
    public IReadOnlyList<CarrierCargo> Cargo { get; init; } = [];

    /// <summary>Sell orders first, then buy orders.</summary>
    public IReadOnlyList<CarrierOrder> Orders { get; init; } = [];

    /// <summary>When Frontier was asked (UTC).</summary>
    public DateTimeOffset Retrieved { get; init; }

    /// <summary>Null when the account has no carrier (no callsign).</summary>
    public static FleetCarrier? From(JsonObject data, DateTimeOffset retrieved)
    {
        ArgumentNullException.ThrowIfNull(data);

        var name = data["name"] as JsonObject;
        var callsign = Str(name?["callsign"]);
        if (string.IsNullOrEmpty(callsign))
            return null;

        var finance = data["finance"] as JsonObject;
        var capacity = data["capacity"] as JsonObject;

        // Cargo comes per lot (bought at different prices): one line per commodity
        var cargo = Items(data["cargo"])
            .Select(c => new CarrierCargo(Str(c["locName"]) is { Length: > 0 } local ? local : Str(c["commodity"]) ?? "?",
                (int)Num(c["qty"]), Num(c["value"]), Bool(c["stolen"]), Bool(c["mission"])))
            .GroupBy(c => (c.Name, c.IsStolen, c.IsMission))
            .Select(g => new CarrierCargo(g.Key.Name, g.Sum(c => c.Tons), g.Sum(c => c.Value), g.Key.IsStolen, g.Key.IsMission))
            .OrderByDescending(c => c.Tons)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var commodities = (data["orders"] as JsonObject)?["commodities"] as JsonObject;
        var orders = Items(commodities?["sales"])
            .Select(o => new CarrierOrder(Str(o["name"]) ?? "?", true, (int)Num(o["stock"]), (int)Num(o["price"]), 0))
            .Concat(Items(commodities?["purchases"])
                .Select(o => new CarrierOrder(Str(o["name"]) ?? "?", false, (int)Num(o["total"]), (int)Num(o["price"]), (int)Num(o["outstanding"]))))
            .ToArray();

        return new FleetCarrier
        {
            Name = VanityName(Str(name?["vanityName"])) ?? Str(name?["filteredVanityName"]) ?? callsign,
            Callsign = callsign,
            System = Str(data["currentStarSystem"]) ?? string.Empty,
            State = Str(data["state"]) ?? string.Empty,
            DockingAccess = Str(data["dockingAccess"]) ?? string.Empty,
            Fuel = (int)Num(data["fuel"]),
            Balance = finance?["bankBalance"] is { } bank ? Num(bank) : Num(data["balance"]),
            Reserved = Num(finance?["bankReservedBalance"]),
            FreeSpace = (int)Num(capacity?["freeSpace"]),
            ShipPacks = (int)Num(capacity?["shipPacks"]),
            ModulePacks = (int)Num(capacity?["modulePacks"]),
            Cargo = cargo,
            Orders = orders,
            Retrieved = retrieved
        };
    }

    /// <summary>The name as hex-encoded UTF-8 ("4D7920436172726965 72"): decoded; anything else as it is.</summary>
    internal static string? VanityName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim();
        if (text.Length % 2 != 0 || !text.All(Uri.IsHexDigit))
            return text;
        try
        {
            return Encoding.UTF8.GetString(Convert.FromHexString(text)).Trim() is { Length: > 0 } decoded ? decoded : null;
        }
        catch (FormatException)
        {
            return text;
        }
    }

    // CAPI sends PHP arrays: a list, an object keyed by id, or [] when empty
    private static IEnumerable<JsonObject> Items(JsonNode? node) => node switch
    {
        JsonArray array => array.OfType<JsonObject>(),
        JsonObject obj => obj.Select(p => p.Value).OfType<JsonObject>(),
        _ => []
    };

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // Numbers sometimes come as strings or floats
    private static long Num(JsonNode? node)
    {
        if (node is not JsonValue v)
            return 0;
        if (v.TryGetValue<long>(out var l))
            return l;
        if (v.TryGetValue<double>(out var d))
            return (long)Math.Round(d);
        return v.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    private static bool Bool(JsonNode? node) =>
        node is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<long>(out var l) && l != 0);
}
