using System.Text.Json;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Edsm;

/// <summary>A journal event ready for EDSM, with the session it belongs to (one upload holds one session).</summary>
internal sealed record EdsmEvent(JsonObject Message, string EventName, DateTimeOffset Timestamp,
    string Commander, string GameVersion, string GameBuild)
{
    /// <summary>Events of one upload share commander and game version.</summary>
    public bool SameSession(EdsmEvent other) =>
        Commander == other.Commander && GameVersion == other.GameVersion && GameBuild == other.GameBuild;
}

/// <summary>
/// Follows the journal as EDSM's journal API expects: keeps the game state (commander, game version,
/// system, station, ship, crew) and adds it to each event as the transient fields _systemAddress,
/// _systemName, _systemCoordinates, _marketId, _stationName and _shipId. Lines are only parsed when
/// they change that state or are going to be sent; everything else costs a set lookup.
/// </summary>
internal sealed class EdsmJournal
{
    /// <summary>Uploading these right away keeps EDSM's position current (EDMC does the same).</summary>
    private static readonly HashSet<string> Triggers = new(StringComparer.Ordinal)
    {
        "Location", "FSDJump", "CarrierJump", "Docked", "Shutdown"
    };

    private static readonly HashSet<string> StateEvents = new(StringComparer.Ordinal)
    {
        "Fileheader", "LoadGame", "Commander", "SetUserShipName", "ShipyardSwap", "Loadout", "ShipyardBuy",
        "Undocked", "Location", "FSDJump", "CarrierJump", "Docked", "JoinACrew", "QuitACrew"
    };

    /// <summary>
    /// Used until EDSM's own list (GET api-journal-v1/discard) is read: the events written most often
    /// that EDSM throws away anyway.
    /// </summary>
    internal static IReadOnlySet<string> DefaultDiscarded { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "Fileheader", "Commander", "Music", "ReceiveText", "SendText", "ShipTargeted", "UnderAttack", "HullDamage",
        "ShieldState", "HeatWarning", "HeatDamage", "FuelScoop", "ReservoirReplenished", "StartJump", "SupercruiseEntry",
        "SupercruiseExit", "SupercruiseDestinationDrop", "NavRoute", "NavRouteClear", "FSSSignalDiscovered", "Scanned",
        "Market", "Outfitting", "Shipyard", "ModuleInfo", "Status", "DockingRequested", "DockingGranted", "Touchdown",
        "Liftoff", "Shutdown", "Screenshot", "Disembark", "Embark", "LaunchSRV", "DockSRV"
    };

    // Swapped whole by the upload loop, read by the journal watcher
    private volatile IReadOnlySet<string> _discarded = DefaultDiscarded;

    private string? _commander;
    private string? _gameVersion;
    private string? _gameBuild;
    private long? _systemAddress;
    private string? _systemName;
    private JsonArray? _coordinates;
    private long? _marketId;
    private string? _stationName;
    private long? _shipId;
    private bool _sendEvents = true;

    public string? Commander => _commander;
    public string? GameVersion => _gameVersion;

    /// <summary>EDSM takes the Live game only: no betas, no Legacy (3.x) clients.</summary>
    public bool IsLiveGame => _gameVersion is { Length: > 0 } version &&
                              !version.StartsWith("3.", StringComparison.Ordinal) &&
                              !version.Contains("beta", StringComparison.OrdinalIgnoreCase);

    /// <summary>EDSM's list of events it doesn't store; null keeps the current one.</summary>
    public void SetDiscarded(IReadOnlySet<string>? discarded)
    {
        if (discarded is { Count: > 0 })
            _discarded = discarded;
    }

    public bool IsDiscarded(string eventName) => _discarded.Contains(eventName);

    public static bool IsTrigger(string eventName) => Triggers.Contains(eventName);

    /// <summary>
    /// Follows one line. Returns the event for EDSM when <paramref name="wanted"/> and it is to be sent:
    /// not discarded, in a Live game whose commander and version are known, and not as a crew member
    /// in someone else's ship.
    /// </summary>
    public EdsmEvent? Apply(string eventName, string line, bool wanted)
    {
        var isState = StateEvents.Contains(eventName);
        var send = wanted && !_discarded.Contains(eventName);
        if (!isState && !send)
            return null;

        JsonObject message;
        try
        {
            if (JsonNode.Parse(line) is not JsonObject parsed)
                return null;
            message = parsed;
        }
        catch (JsonException)
        {
            return null;
        }

        if (isState)
            Update(eventName, message);

        if (!send || !_sendEvents || !IsLiveGame || _commander is null ||
            message["timestamp"] is not JsonValue stamp || !stamp.TryGetValue<DateTimeOffset>(out var timestamp))
            return null;

        message["_systemAddress"] = _systemAddress;
        message["_systemName"] = _systemName;
        message["_systemCoordinates"] = _coordinates?.DeepClone();
        message["_marketId"] = _marketId;
        message["_stationName"] = _stationName;
        message["_shipId"] = _shipId;

        return new EdsmEvent(message, eventName, timestamp, _commander, _gameVersion!, _gameBuild ?? string.Empty);
    }

    private void Update(string eventName, JsonObject e)
    {
        switch (eventName)
        {
            case "Fileheader":
                // A new game session: nothing of the previous one carries over
                _commander = null;
                _gameVersion = Str(e, "gameversion");
                _gameBuild = Str(e, "build");
                ClearPosition();
                _shipId = null;
                _sendEvents = true;
                break;

            case "LoadGame":
                _commander = Str(e, "Commander") ?? _commander;
                _gameVersion = Str(e, "gameversion") ?? _gameVersion;
                _gameBuild = Str(e, "build") ?? _gameBuild;
                _shipId = Long(e, "ShipID") ?? _shipId;
                ClearPosition();
                _sendEvents = true;
                break;

            case "Commander":
                _commander = Str(e, "Name") ?? _commander;
                break;

            case "SetUserShipName":
            case "ShipyardSwap":
            case "Loadout":
                _shipId = Long(e, "ShipID") ?? _shipId;
                break;

            case "ShipyardBuy":
                _shipId = null;
                break;

            case "Undocked":
                _marketId = null;
                _stationName = null;
                break;

            case "Location":
            case "FSDJump":
            case "CarrierJump":
            case "Docked":
                Arrive(e);
                break;

            case "JoinACrew":
                // In another commander's ship: their journey, not ours
                _sendEvents = string.Equals(Str(e, "Captain"), _commander, StringComparison.OrdinalIgnoreCase);
                ClearPosition();
                break;

            case "QuitACrew":
                _sendEvents = true;
                ClearPosition();
                break;
        }
    }

    private void Arrive(JsonObject e)
    {
        var system = Str(e, "StarSystem");
        if (system is "ProvingGround" or "CQC")
        {
            ClearPosition();
            return;
        }

        if (system is not null)
        {
            if (system != _systemName)
            {
                _coordinates = null;
                _systemAddress = null;
            }

            _systemName = system;
        }

        _systemAddress = Long(e, "SystemAddress") ?? _systemAddress;
        if (e["StarPos"] is JsonArray position)
            _coordinates = (JsonArray)position.DeepClone();
        if (Long(e, "MarketID") is { } marketId)
            _marketId = marketId;
        if (Str(e, "StationName") is { } station)
            _stationName = station;
    }

    private void ClearPosition()
    {
        _systemAddress = null;
        _systemName = null;
        _coordinates = null;
        _marketId = null;
        _stationName = null;
    }

    private static string? Str(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static long? Long(JsonObject e, string name) =>
        e[name] is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;
}
