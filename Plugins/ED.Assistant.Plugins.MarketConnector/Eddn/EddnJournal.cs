using System.Text.Json;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Eddn;

/// <summary>An EDDN message built from a journal line, with the line's time (old lines are not sent).</summary>
internal sealed record EddnJournalMessage(JsonObject Message, DateTimeOffset Timestamp);

/// <summary>
/// System, body and scan data for EDDN, built from the journal the way EDMC's eddn plugin builds it:
/// journal/1 (Docked, FSDJump, Location, CarrierJump, Scan, SAASignalsFound), fssdiscoveryscan/1,
/// fssallbodiesfound/1, fssbodysignals/1, fsssignaldiscovered/1 (one message per system's signals),
/// navbeaconscan/1, codexentry/1, approachsettlement/1 and scanbarycentre/1.
/// <para>
/// Keeps what EDDN needs that the line may lack: the commander, game version and build, the
/// Horizons/Odyssey flags, and the current system's name, address and position (StarPos). Personal
/// data EDDN refuses is removed (localised names, fines, fuel, reputation...). An event whose
/// SystemAddress isn't the current system's is not sent: its position would be wrong.
/// </para>
/// <para>
/// Lines are only parsed when they change that state or are going to be sent; any other line costs
/// two set lookups. Used on the journal watcher's thread only.
/// </para>
/// </summary>
internal sealed class EddnJournal
{
    public const string JournalSchema = "https://eddn.edcd.io/schemas/journal/1";
    public const string FssDiscoveryScanSchema = "https://eddn.edcd.io/schemas/fssdiscoveryscan/1";
    public const string FssAllBodiesFoundSchema = "https://eddn.edcd.io/schemas/fssallbodiesfound/1";
    public const string FssBodySignalsSchema = "https://eddn.edcd.io/schemas/fssbodysignals/1";
    public const string FssSignalDiscoveredSchema = "https://eddn.edcd.io/schemas/fsssignaldiscovered/1";
    public const string NavBeaconScanSchema = "https://eddn.edcd.io/schemas/navbeaconscan/1";
    public const string CodexEntrySchema = "https://eddn.edcd.io/schemas/codexentry/1";
    public const string ApproachSettlementSchema = "https://eddn.edcd.io/schemas/approachsettlement/1";
    public const string ScanBaryCentreSchema = "https://eddn.edcd.io/schemas/scanbarycentre/1";

    private const string SignalEvent = "FSSSignalDiscovered";

    /// <summary>Mission targets are personal: EDDN doesn't take them.</summary>
    private const string MissionTarget = "$USS_Type_MissionTarget;";

    /// <summary>A system's signals beyond this are not collected (a station-dense system lists a few dozen).</summary>
    internal const int MaxSignals = 500;

    private static readonly HashSet<string> StateEvents = new(StringComparer.Ordinal)
    {
        "Fileheader", "LoadGame", "Commander", "Location", "FSDJump", "CarrierJump", "Docked", "Undocked"
    };

    private static readonly HashSet<string> SentEvents = new(StringComparer.Ordinal)
    {
        "Docked", "FSDJump", "Location", "CarrierJump", "Scan", "SAASignalsFound", "FSSDiscoveryScan",
        "FSSAllBodiesFound", "FSSBodySignals", SignalEvent, "NavBeaconScan", "CodexEntry", "ApproachSettlement",
        "ScanBaryCentre"
    };

    /// <summary>Personal data EDDN's journal schema refuses (EDMC removes the same).</summary>
    private static readonly string[] PersonalKeys =
        ["ActiveFine", "CockpitBreach", "BoostUsed", "FuelLevel", "FuelUsed", "JumpDist", "Latitude", "Longitude", "Wanted"];

    private static readonly string[] PersonalFactionKeys = ["HappiestSystem", "HomeSystem", "MyReputation", "SquadronFaction"];

    private string? _commander;
    private string? _gameVersion;
    private string? _gameBuild;
    private bool? _horizons;
    private bool? _odyssey;
    private long? _systemAddress;
    private string? _systemName;
    private JsonArray? _starPos;

    // The current system's FSSSignalDiscovered lines, sent together when another event comes
    private readonly List<JsonObject> _signals = [];
    private DateTimeOffset _signalsAt;

    public string? Commander => _commander;

    /// <summary>Docked at a station or carrier (Docked, Undocked, Location's Docked flag, jumps).</summary>
    public bool IsDocked { get; private set; }

    /// <summary>Betas send to EDDN's test schemas: nothing is sent from them here.</summary>
    public bool IsBeta => _gameVersion?.Contains("beta", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Follows one line; adds what it makes for EDDN to <paramref name="output"/>. With
    /// <paramref name="wanted"/> false only the state is kept up to date.
    /// </summary>
    public void Apply(string eventName, string line, bool wanted, List<EddnJournalMessage> output)
    {
        // Any other event ends the run of signal lines: they go as one message
        if (_signals.Count > 0 && !string.Equals(eventName, SignalEvent, StringComparison.Ordinal))
            FlushSignals(output);

        var isState = StateEvents.Contains(eventName);
        var send = wanted && SentEvents.Contains(eventName);
        if (!isState && !send)
            return;

        JsonObject entry;
        try
        {
            if (JsonNode.Parse(line) is not JsonObject parsed)
                return;
            entry = parsed;
        }
        catch (JsonException)
        {
            return;
        }

        if (isState)
            Update(eventName, entry);

        if (!send || !CanSend || entry["timestamp"] is not JsonValue stamp || !stamp.TryGetValue<DateTimeOffset>(out var timestamp))
            return;

        var message = eventName switch
        {
            "Docked" or "FSDJump" or "Location" or "CarrierJump" => Journal(entry, "StarSystem"),
            "Scan" or "SAASignalsFound" => Journal(entry, "StarSystem"),
            "FSSDiscoveryScan" => Located(FssDiscoveryScanSchema, Without(entry, "Progress"), "SystemName"),
            "FSSAllBodiesFound" => Located(FssAllBodiesFoundSchema, entry, "SystemName"),
            "FSSBodySignals" => Located(FssBodySignalsSchema, entry, "StarSystem"),
            "NavBeaconScan" => Located(NavBeaconScanSchema, entry, "StarSystem"),
            "CodexEntry" => Located(CodexEntrySchema, Without(entry, "IsNewEntry", "NewTraitsDiscovered"), "System"),
            "ApproachSettlement" => ApproachSettlement(entry),
            "ScanBaryCentre" => Located(ScanBaryCentreSchema, entry, "StarSystem"),
            SignalEvent => AddSignal(entry, timestamp),
            _ => null
        };

        if (message is not null)
            output.Add(new EddnJournalMessage(message, timestamp));
    }

    /// <summary>The commander and version are known, and the game isn't a beta.</summary>
    private bool CanSend => _commander is { Length: > 0 } && _gameVersion is { Length: > 0 } && !IsBeta;

    private void Update(string eventName, JsonObject entry)
    {
        switch (eventName)
        {
            case "Fileheader":
                // A new game session: what was known of the last one no longer holds
                _commander = null;
                _horizons = null;
                _odyssey = null;
                _systemAddress = null;
                _systemName = null;
                _starPos = null;
                IsDocked = false;
                _gameVersion = Text(entry["gameversion"]);
                _gameBuild = Text(entry["build"]);
                break;
            case "LoadGame":
                _commander = Text(entry["Commander"]) ?? _commander;
                _gameVersion = Text(entry["gameversion"]) ?? _gameVersion;
                _gameBuild = Text(entry["build"]) ?? _gameBuild;
                _horizons = Flag(entry["Horizons"]);
                _odyssey = Flag(entry["Odyssey"]);
                break;
            case "Commander":
                _commander = Text(entry["Name"]) ?? _commander;
                break;
            case "Location" or "FSDJump" or "CarrierJump":
                _systemName = Text(entry["StarSystem"]);
                _systemAddress = Address(entry["SystemAddress"]);
                _starPos = entry["StarPos"] is JsonArray { Count: 3 } pos ? (JsonArray)pos.DeepClone() : null;
                IsDocked = Flag(entry["Docked"]) == true;
                break;
            case "Docked":
                IsDocked = true;
                break;
            case "Undocked":
                IsDocked = false;
                break;
        }
    }

    /// <summary>journal/1: personal data removed, the system's position added.</summary>
    private JsonObject? Journal(JsonObject entry, string systemKey)
    {
        foreach (var key in PersonalKeys)
            entry.Remove(key);

        if (entry["Factions"] is JsonArray factions)
        {
            foreach (var faction in factions.OfType<JsonObject>())
            {
                foreach (var key in PersonalFactionKeys)
                    faction.Remove(key);
            }
        }

        return Located(JournalSchema, entry, systemKey);
    }

    /// <summary>approachsettlement/1 needs the settlement's position: the line has it only near the surface.</summary>
    private JsonObject? ApproachSettlement(JsonObject entry) =>
        entry["Latitude"] is null || entry["Longitude"] is null ? null : Located(ApproachSettlementSchema, entry, "StarSystem");

    /// <summary>
    /// The entry as an EDDN message of <paramref name="schema"/>, in the current system: its address,
    /// name (under <paramref name="systemKey"/>) and StarPos added when missing. Null when the line
    /// is about another system or the current one isn't known yet.
    /// </summary>
    private JsonObject? Located(string schema, JsonObject entry, string systemKey)
    {
        if (_systemAddress is not { } address || _systemName is null || _starPos is null)
            return null;
        if (entry["SystemAddress"] is { } own && Address(own) != address)
            return null;

        entry["SystemAddress"] = address;
        if (entry[systemKey] is null)
            entry[systemKey] = _systemName;
        if (entry["StarPos"] is null)
            entry["StarPos"] = _starPos.DeepClone();

        return Envelope(schema, entry);
    }

    /// <summary>One FSSSignalDiscovered line: collected until the run ends. Never a message by itself.</summary>
    private JsonObject? AddSignal(JsonObject entry, DateTimeOffset timestamp)
    {
        if (_systemAddress is null || Address(entry["SystemAddress"]) != _systemAddress)
            return null;
        if (Text(entry["USSType"]) == MissionTarget || _signals.Count >= MaxSignals)
            return null;

        // The message carries the event, system and flags once; each signal keeps its own time
        entry.Remove("event");
        entry.Remove("SystemAddress");
        entry.Remove("TimeRemaining");
        if (_signals.Count == 0)
            _signalsAt = timestamp;
        _signals.Add(entry);
        return null;
    }

    private void FlushSignals(List<EddnJournalMessage> output)
    {
        var message = new JsonObject
        {
            ["event"] = SignalEvent,
            ["timestamp"] = _signals[0]["timestamp"]?.DeepClone(),
            ["signals"] = new JsonArray([.. _signals])
        };
        _signals.Clear();

        if (CanSend && Located(FssSignalDiscoveredSchema, message, "StarSystem") is { } envelope)
            output.Add(new EddnJournalMessage(envelope, _signalsAt));
    }

    private JsonObject Envelope(string schema, JsonObject message)
    {
        RemoveLocalised(message);
        if (_horizons is { } horizons)
            message["horizons"] = horizons;
        if (_odyssey is { } odyssey)
            message["odyssey"] = odyssey;

        return new JsonObject
        {
            ["$schemaRef"] = schema,
            ["header"] = new JsonObject
            {
                ["uploaderID"] = _commander,
                ["softwareName"] = EddnMessages.SoftwareName,
                ["softwareVersion"] = MarketHttp.Version,
                ["gameversion"] = _gameVersion,
                ["gamebuild"] = _gameBuild ?? ""
            },
            ["message"] = message
        };
    }

    private static JsonObject Without(JsonObject entry, params string[] keys)
    {
        foreach (var key in keys)
            entry.Remove(key);
        return entry;
    }

    /// <summary>"Name_Localised" and the like, at any depth: EDDN takes the game's symbols only.</summary>
    internal static void RemoveLocalised(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                List<string>? localised = null;
                foreach (var (key, value) in obj)
                {
                    if (key.EndsWith("_Localised", StringComparison.Ordinal))
                        (localised ??= []).Add(key);
                    else
                        RemoveLocalised(value);
                }
                if (localised is not null)
                {
                    foreach (var key in localised)
                        obj.Remove(key);
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                    RemoveLocalised(item);
                break;
        }
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static bool? Flag(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? value.GetValue<bool>() : null;

    private static long? Address(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<long>(out var address) ? address : null;
}
