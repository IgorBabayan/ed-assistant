using System.Text.Json;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Inara;

/// <summary>One Inara API event, with the commander it belongs to (an upload is for one commander).</summary>
internal sealed record InaraEvent(string Name, DateTimeOffset Timestamp, JsonNode Data, string Commander)
{
    /// <summary>Arrivals and dockings: uploaded without waiting for more, so Inara's location stays current.</summary>
    public bool IsUrgent => Name is "addCommanderTravelFSDJump" or "addCommanderTravelDock" or "addCommanderTravelCarrierJump"
        or "setCommanderTravelLocation";
}

/// <summary>
/// Turns journal lines into Inara API events, as EDMC's Inara plugin does: travel (jumps, dockings,
/// carrier jumps, landings, location), credits, ranks and their progress, the current ship and its
/// loadout, and the game statistics. Only those events' lines are parsed; everything else costs a
/// set lookup.
/// </summary>
internal sealed class InaraJournal
{
    private static readonly HashSet<string> Handled = new(StringComparer.Ordinal)
    {
        "Fileheader", "LoadGame", "Commander", "Rank", "Progress", "Loadout", "ShipyardSwap", "ShipyardBuy",
        "Location", "FSDJump", "Docked", "Undocked", "CarrierJump", "Touchdown", "Statistics"
    };

    // Journal rank names → Inara's
    private static readonly (string Journal, string Inara)[] Ranks =
    [
        ("Combat", "combat"), ("Trade", "trade"), ("Explore", "explore"), ("Soldier", "soldier"),
        ("Exobiologist", "exobiologist"), ("CQC", "cqc"), ("Federation", "federation"), ("Empire", "empire")
    ];

    private string? _commander;
    private string? _gameVersion;
    private string? _shipType;
    private long? _shipId;
    private string? _system;
    private JsonArray? _coordinates;
    private string? _station;
    private long? _marketId;

    public string? Commander => _commander;

    /// <summary>Inara follows the Live game only: no betas, no Legacy (3.x) clients.</summary>
    public bool IsLiveGame => _gameVersion is { Length: > 0 } version &&
                              !version.StartsWith("3.", StringComparison.Ordinal) &&
                              !version.Contains("beta", StringComparison.OrdinalIgnoreCase);

    public static bool Handles(string eventName) => Handled.Contains(eventName);

    /// <summary>Follows one line; returns its Inara events when <paramref name="wanted"/> (empty otherwise).</summary>
    public IReadOnlyList<InaraEvent> Apply(string eventName, string line, bool wanted)
    {
        if (!Handled.Contains(eventName))
            return [];

        JsonObject e;
        try
        {
            if (JsonNode.Parse(line) is not JsonObject parsed)
                return [];
            e = parsed;
        }
        catch (JsonException)
        {
            return [];
        }

        var data = Map(eventName, e);
        if (!wanted || data.Count == 0 || _commander is null || !IsLiveGame ||
            e["timestamp"] is not JsonValue stamp || !stamp.TryGetValue<DateTimeOffset>(out var timestamp))
            return [];

        return [.. data.Select(d => new InaraEvent(d.Name, timestamp, d.Data, _commander))];
    }

    /// <summary>Updates the state from the event and returns the Inara events it makes.</summary>
    private List<(string Name, JsonNode Data)> Map(string eventName, JsonObject e)
    {
        var events = new List<(string, JsonNode)>();
        switch (eventName)
        {
            case "Fileheader":
                _commander = null;
                _gameVersion = Str(e, "gameversion");
                _shipType = null;
                _shipId = null;
                ClearPosition();
                break;

            case "LoadGame":
                _commander = Str(e, "Commander") ?? _commander;
                _gameVersion = Str(e, "gameversion") ?? _gameVersion;
                ClearPosition();
                if (Long(e, "Credits") is { } credits)
                    events.Add(("setCommanderCredits", new JsonObject
                    {
                        ["commanderCredits"] = credits,
                        ["commanderLoan"] = Long(e, "Loan") ?? 0
                    }));
                if (Str(e, "Ship") is { } ship && IsShip(ship) && Long(e, "ShipID") is { } shipId)
                {
                    _shipType = ship.ToLowerInvariant();
                    _shipId = shipId;
                    events.Add(("setCommanderShip", Ship(e, Str(e, "ShipName"), Str(e, "ShipIdent"))));
                }
                break;

            case "Commander":
                _commander = Str(e, "Name") ?? _commander;
                break;

            case "Rank":
            case "Progress":
                var ranks = new JsonArray();
                foreach (var (journal, inara) in Ranks)
                {
                    if (Long(e, journal) is not { } value)
                        continue;
                    ranks.Add(eventName == "Rank"
                        ? new JsonObject { ["rankName"] = inara, ["rankValue"] = value }
                        : new JsonObject { ["rankName"] = inara, ["rankProgress"] = Math.Clamp(value, 0, 100) / 100.0 });
                }
                if (ranks.Count > 0)
                    events.Add(("setCommanderRankPilot", ranks));
                break;

            case "ShipyardSwap":
                _shipType = Str(e, "ShipType")?.ToLowerInvariant() ?? _shipType;
                _shipId = Long(e, "ShipID") ?? _shipId;
                break;

            case "ShipyardBuy":
                _shipType = null;
                _shipId = null;
                break;

            case "Loadout":
                if (Str(e, "Ship") is not { } loadoutShip || !IsShip(loadoutShip) || Long(e, "ShipID") is not { } loadoutId)
                    break;
                _shipType = loadoutShip.ToLowerInvariant();
                _shipId = loadoutId;
                var details = Ship(e, Str(e, "ShipName"), Str(e, "ShipIdent"));
                Copy(e, "HullValue", details, "shipHullValue");
                Copy(e, "ModulesValue", details, "shipModulesValue");
                Copy(e, "Rebuy", details, "shipRebuyCost");
                Copy(e, "MaxJumpRange", details, "shipMaxJumpRange");
                Copy(e, "CargoCapacity", details, "shipCargoCapacity");
                events.Add(("setCommanderShip", details));
                events.Add(("setCommanderShipLoadout", new JsonObject
                {
                    ["shipType"] = _shipType,
                    ["shipGameID"] = _shipId,
                    ["shipLoadout"] = Modules(e["Modules"] as JsonArray)
                }));
                break;

            case "Location":
                Arrive(e);
                var location = new JsonObject { ["starsystemName"] = _system };
                if (e["Docked"] is JsonValue docked && docked.TryGetValue<bool>(out var isDocked) && isDocked)
                {
                    location["stationName"] = _station;
                    location["marketID"] = _marketId;
                }
                AddShip(location);
                if (_system is not null)
                    events.Add(("setCommanderTravelLocation", location));
                break;

            case "FSDJump":
                Arrive(e);
                var jump = new JsonObject
                {
                    ["starsystemName"] = _system,
                    ["starsystemCoords"] = _coordinates?.DeepClone(),
                    ["jumpDistance"] = Double(e, "JumpDist")
                };
                AddShip(jump);
                if (Bool(e, "Taxi") == true)
                    jump["isTaxiShuttle"] = true;
                if (_system is not null)
                    events.Add(("addCommanderTravelFSDJump", jump));
                break;

            case "Docked":
                Arrive(e);
                var dock = new JsonObject
                {
                    ["starsystemName"] = _system,
                    ["stationName"] = _station,
                    ["marketID"] = _marketId
                };
                AddShip(dock);
                if (Bool(e, "Taxi") == true)
                    dock["isTaxiShuttle"] = true;
                if (_system is not null && _station is not null)
                    events.Add(("addCommanderTravelDock", dock));
                break;

            case "Undocked":
                _station = null;
                _marketId = null;
                break;

            case "CarrierJump":
                Arrive(e);
                // Only while aboard (docked at) the carrier: then the commander moved with it
                if (Bool(e, "Docked") == true && _system is not null)
                {
                    var carrierJump = new JsonObject
                    {
                        ["starsystemName"] = _system,
                        ["starsystemCoords"] = _coordinates?.DeepClone(),
                        ["stationName"] = _station,
                        ["marketID"] = _marketId
                    };
                    AddShip(carrierJump);
                    events.Add(("addCommanderTravelCarrierJump", carrierJump));
                }
                break;

            case "Touchdown":
                if (Bool(e, "PlayerControlled") == false)
                    break;
                _system = Str(e, "StarSystem") ?? _system;
                var land = new JsonObject
                {
                    ["starsystemName"] = _system,
                    ["starsystemBodyName"] = Str(e, "Body")
                };
                if (Double(e, "Latitude") is { } latitude && Double(e, "Longitude") is { } longitude)
                    land["starsystemBodyCoords"] = new JsonArray(latitude, longitude);
                AddShip(land);
                if (_system is not null)
                    events.Add(("addCommanderTravelLand", land));
                break;

            case "Statistics":
                // The whole set: Inara replaces what it has, a partial one would erase the rest
                var statistics = (JsonObject)e.DeepClone();
                statistics.Remove("timestamp");
                statistics.Remove("event");
                events.Add(("setCommanderGameStatistics", statistics));
                break;
        }

        return events;
    }

    private JsonObject Ship(JsonObject e, string? name, string? ident)
    {
        var ship = new JsonObject
        {
            ["shipType"] = _shipType,
            ["shipGameID"] = _shipId,
            ["isCurrentShip"] = true
        };
        if (name is not null)
            ship["shipName"] = name;
        if (ident is not null)
            ship["shipIdent"] = ident;
        return ship;
    }

    private void AddShip(JsonObject data)
    {
        if (_shipType is null || _shipId is null)
            return;
        data["shipType"] = _shipType;
        data["shipGameID"] = _shipId;
    }

    /// <summary>Loadout modules in Inara's shape, engineering included.</summary>
    private static JsonArray Modules(JsonArray? modules)
    {
        var result = new JsonArray();
        foreach (var module in modules?.OfType<JsonObject>() ?? [])
        {
            if (Str(module, "Slot") is not { } slot || Str(module, "Item") is not { } item)
                continue;

            var entry = new JsonObject { ["slotName"] = slot, ["itemName"] = item };
            Copy(module, "Value", entry, "itemValue");
            Copy(module, "Health", entry, "itemHealth");
            Copy(module, "On", entry, "isOn");
            Copy(module, "Priority", entry, "itemPriority");
            Copy(module, "AmmoInClip", entry, "itemAmmoClip");
            Copy(module, "AmmoInHopper", entry, "itemAmmoHopper");

            if (module["Engineering"] is JsonObject engineering)
            {
                var blueprint = new JsonObject();
                Copy(engineering, "BlueprintName", blueprint, "blueprintName");
                Copy(engineering, "Level", blueprint, "blueprintLevel");
                Copy(engineering, "Quality", blueprint, "blueprintQuality");
                Copy(engineering, "ExperimentalEffect", blueprint, "experimentalEffect");

                var modifiers = new JsonArray();
                foreach (var modifier in (engineering["Modifiers"] as JsonArray)?.OfType<JsonObject>() ?? [])
                {
                    var m = new JsonObject();
                    Copy(modifier, "Label", m, "name");
                    Copy(modifier, "Value", m, "value");
                    Copy(modifier, "OriginalValue", m, "originalValue");
                    if (modifier["LessIsGood"] is JsonValue less && less.TryGetValue<long>(out var lessIsGood))
                        m["lessIsGood"] = lessIsGood != 0;
                    modifiers.Add(m);
                }
                blueprint["modifiers"] = modifiers;
                entry["engineering"] = blueprint;
            }

            result.Add(entry);
        }

        return result;
    }

    private void Arrive(JsonObject e)
    {
        var system = Str(e, "StarSystem");
        if (system is not null && system != _system)
            _coordinates = null;
        _system = system ?? _system;
        if (e["StarPos"] is JsonArray position)
            _coordinates = (JsonArray)position.DeepClone();
        _station = Str(e, "StationName_Localised") ?? Str(e, "StationName") ?? (e.ContainsKey("StarSystem") ? null : _station);
        _marketId = Long(e, "MarketID") ?? (_station is null ? null : _marketId);
    }

    private void ClearPosition()
    {
        _system = null;
        _coordinates = null;
        _station = null;
        _marketId = null;
    }

    /// <summary>A ship, not an SRV or (on foot) a suit.</summary>
    private static bool IsShip(string type) =>
        !type.Contains("suit", StringComparison.OrdinalIgnoreCase) &&
        !type.Contains("buggy", StringComparison.OrdinalIgnoreCase) &&
        !type.Contains("_srv", StringComparison.OrdinalIgnoreCase);

    private static void Copy(JsonObject from, string name, JsonObject to, string as_)
    {
        if (from[name] is JsonValue value)
            to[as_] = value.DeepClone();
    }

    private static string? Str(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static long? Long(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;

    private static double? Double(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    private static bool? Bool(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}
