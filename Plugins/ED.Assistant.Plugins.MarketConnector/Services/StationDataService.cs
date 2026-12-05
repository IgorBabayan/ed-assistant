using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Plugins.MarketConnector.Services;

/// <summary>What the last docking did with the station's data, for the Frontier settings tab.</summary>
public interface IStationDataStatus
{
    string? LastResult { get; }
    event EventHandler? Changed;
}

/// <summary>
/// EDMC's core loop: on every Docked (station, fleet carrier, planetary port or Odyssey settlement)
/// it reads the station's market, outfitting and shipyard from Frontier's Companion API and sends
/// them to EDDN. Journal lines are only looked at by event name; only Fileheader, LoadGame,
/// Commander and Docked are parsed. Docking work runs on one background loop, newest docking first.
/// A message EDDN can't take now (down, offline) goes to the outbox, which sends it later, after a
/// restart too.
/// </summary>
internal sealed class StationDataService : IPluginBackgroundService, IStationDataStatus, IDisposable
{
    /// <summary>Docked lines older than this are the journal catching up, not a docking now.</summary>
    internal static readonly TimeSpan MaxEventAge = TimeSpan.FromMinutes(2);

    /// <summary>Docking at the same market again within this is not sent twice.</summary>
    internal static readonly TimeSpan SameMarketCooldown = TimeSpan.FromSeconds(60);

    /// <summary>CAPI can still describe the previous station for a few seconds after Docked.</summary>
    internal const int StationAttempts = 3;

    internal sealed class FileheaderEvent
    {
        public string? GameVersion { get; set; }
    }

    internal sealed class LoadGameEvent
    {
        public string? Commander { get; set; }
        public string? GameVersion { get; set; }
        public bool? Horizons { get; set; }
        public bool? Odyssey { get; set; }
    }

    internal sealed class CommanderEvent
    {
        public string? Name { get; set; }
    }

    internal sealed class DockedEvent
    {
        public DateTimeOffset Timestamp { get; set; }
        public string? StarSystem { get; set; }
        public string? StationName { get; set; }
        public string? StationType { get; set; }
        public long MarketId { get; set; }
        public string[]? StationServices { get; set; }
    }

    /// <summary>What the journal said about the game running now.</summary>
    internal sealed record GameState(string? Commander, string? GameVersion, bool? Horizons, bool? Odyssey)
    {
        public bool IsBeta => GameVersion?.Contains("beta", StringComparison.OrdinalIgnoreCase) == true;

        /// <summary>3.8 clients play Legacy; anything else (or not known yet) Live.</summary>
        public Galaxy Galaxy => GameVersion?.StartsWith("3.", StringComparison.Ordinal) == true ? Galaxy.Legacy : Galaxy.Live;
    }

    internal sealed record Docking(DockedEvent Docked, GameState Game);

    private readonly IPluginHost _host;
    private readonly IFrontierSession _session;
    private readonly ICapiClient _capi;
    private readonly IEddnSender _eddn;
    private readonly IPluginSettings<EddnSettings> _settings;
    private readonly IEddnOutbox? _outbox;
    private readonly TimeProvider _time;
    private readonly TimeSpan _capiLag;
    private readonly string _softwareVersion;
    private readonly Channel<Docking> _dockings = Channel.CreateBounded<Docking>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });

    private GameState _game = new(null, null, null, null);
    private long _lastMarketId;
    private DateTimeOffset _lastMarketAt;
    private volatile string? _lastResult;

    public StationDataService(IPluginHost host, IFrontierSession session, ICapiClient capi, IEddnSender eddn,
        IPluginSettings<EddnSettings> settings, IEddnOutbox outbox)
        : this(host, session, capi, eddn, settings, TimeProvider.System, TimeSpan.FromSeconds(5), MarketHttp.Version, outbox)
    {
    }

    internal StationDataService(IPluginHost host, IFrontierSession session, ICapiClient capi, IEddnSender eddn,
        IPluginSettings<EddnSettings> settings, TimeProvider time, TimeSpan capiLag, string softwareVersion,
        IEddnOutbox? outbox = null)
    {
        _host = host;
        _session = session;
        _capi = capi;
        _eddn = eddn;
        _settings = settings;
        _outbox = outbox;
        _time = time;
        _capiLag = capiLag;
        _softwareVersion = softwareVersion;
        _host.JournalLinesRead += OnLinesRead;
    }

    public string? LastResult => _lastResult;

    public event EventHandler? Changed;

    internal GameState Game => Volatile.Read(ref _game);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await foreach (var docking in _dockings.Reader.ReadAllAsync(cancellationToken))
        {
            try
            {
                await HandleAsync(docking, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is CapiException or FrontierAuthException)
            {
                Report($"Station data of {docking.Docked.StationName} not sent: {ex.Message}");
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Market Connector: station data failed: {ex}");
                Report($"Station data of {docking.Docked.StationName} not sent: {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        _host.JournalLinesRead -= OnLinesRead;
        _dockings.Writer.TryComplete();
    }

    /// <summary>On the journal watcher's thread: only remembers state and queues dockings.</summary>
    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        foreach (var entry in batch.Entries)
        {
            switch (entry.Event)
            {
                case "Fileheader" when entry.Deserialize<FileheaderEvent>() is { } header:
                    // A new game session: forget the previous one's flags
                    Volatile.Write(ref _game, new GameState(null, header.GameVersion, null, null));
                    break;
                case "LoadGame" when entry.Deserialize<LoadGameEvent>() is { } load:
                    var game = Game;
                    Volatile.Write(ref _game, game with
                    {
                        Commander = load.Commander ?? game.Commander,
                        GameVersion = load.GameVersion ?? game.GameVersion,
                        Horizons = load.Horizons,
                        Odyssey = load.Odyssey
                    });
                    break;
                case "Commander" when entry.Deserialize<CommanderEvent>() is { Name.Length: > 0 } commander:
                    Volatile.Write(ref _game, Game with { Commander = commander.Name });
                    break;
                case "Docked" when entry.Deserialize<DockedEvent>() is { MarketId: > 0 } docked:
                    if (_time.GetUtcNow() - docked.Timestamp <= MaxEventAge)
                        _dockings.Writer.TryWrite(new Docking(docked, Game));
                    break;
            }
        }
    }

    internal async Task HandleAsync(Docking docking, CancellationToken cancellationToken)
    {
        var (docked, game) = docking;
        if (!_settings.Current.SendStationData || game.IsBeta)
            return;

        var services = docked.StationServices ?? [];
        var wantMarket = services.Contains("commodities", StringComparer.OrdinalIgnoreCase);
        var wantShipyard = services.Contains("outfitting", StringComparer.OrdinalIgnoreCase)
                           || services.Contains("shipyard", StringComparer.OrdinalIgnoreCase);
        if (!wantMarket && !wantShipyard)
            return;

        if (!_session.IsSignedIn)
        {
            Report($"Docked at {docked.StationName}: sign in to Frontier (Settings → Frontier) to send its market to EDDN.");
            return;
        }

        var now = _time.GetUtcNow();
        if (docked.MarketId == _lastMarketId && now - _lastMarketAt < SameMarketCooldown)
            return;
        _lastMarketId = docked.MarketId;
        _lastMarketAt = now;

        var galaxy = game.Galaxy;
        var commander = _session.Commander ?? await ReadCommanderAsync(galaxy, cancellationToken);
        if (commander is null)
            return;

        // Never send another account's data under this commander (EDMC checks the same)
        if (game.Commander is { } playing && !string.Equals(playing, commander, StringComparison.OrdinalIgnoreCase))
        {
            Report($"Signed in to Frontier as CMDR {commander} but playing CMDR {playing}: station data not sent.");
            return;
        }

        var station = new StationContext(commander, docked.StarSystem ?? "", docked.StationName ?? "", docked.MarketId,
            galaxy, game.Horizons, game.Odyssey, now);
        var sent = new List<string>();
        var failed = false;
        var queued = false;

        if (wantMarket && await ReadStationAsync(galaxy, CapiClient.Market, docked.MarketId, cancellationToken) is { } market)
            await SendAsync(EddnMessages.Commodity(market, station, _softwareVersion), "market");

        if (wantShipyard && await ReadStationAsync(galaxy, CapiClient.Shipyard, docked.MarketId, cancellationToken) is { } shipyard)
        {
            await SendAsync(EddnMessages.Outfitting(shipyard, station, _softwareVersion), "outfitting");
            await SendAsync(EddnMessages.Shipyard(shipyard, station, _softwareVersion), "shipyard");
        }

        var at = now.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        var later = queued ? "; the rest will be sent when EDDN can be reached" : failed ? "; some data couldn't be sent" : "";
        Report(sent.Count > 0
            ? $"Sent {string.Join(", ", sent)} of {docked.StationName} to EDDN ({at}){later}."
            : queued
                ? $"EDDN couldn't be reached: station data of {docked.StationName} will be sent later ({at})."
                : failed
                    ? $"Station data of {docked.StationName} couldn't be sent to EDDN ({at})."
                    : $"Frontier had no station data for {docked.StationName} ({at}).");

        async Task SendAsync(JsonObject? message, string what)
        {
            if (message is null)
                return;
            switch (await _eddn.SendAsync(message, cancellationToken))
            {
                case EddnResult.Sent:
                    sent.Add(what);
                    break;
                case EddnResult.Failed when _outbox is not null:
                    // Down or offline: the outbox tries again, after a restart too
                    _outbox.Enqueue(message);
                    queued = true;
                    break;
                default:
                    failed = true;
                    break;
            }
        }
    }

    /// <summary>The CAPI commander of the signed-in account, from /profile, kept by the session.</summary>
    private async Task<string?> ReadCommanderAsync(Galaxy galaxy, CancellationToken cancellationToken)
    {
        var profile = await _capi.GetAsync(galaxy, CapiClient.Profile, cancellationToken);
        if ((string?)profile?["commander"]?["name"] is not { Length: > 0 } name)
            return null;
        _session.SetCommander(name);
        return name;
    }

    /// <summary>
    /// The endpoint's data once it describes the docked market: right after Docked, CAPI may still
    /// answer with the previous station, so it is asked again a few seconds later.
    /// </summary>
    private async Task<JsonObject?> ReadStationAsync(Galaxy galaxy, string endpoint, long marketId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var data = await _capi.GetAsync(galaxy, endpoint, cancellationToken);
            if (data is null)
                return null;
            if (data["id"] is JsonValue id && id.TryGetValue<long>(out var current) && current == marketId)
                return data;
            if (attempt >= StationAttempts)
            {
                Trace.WriteLine($"Market Connector: CAPI {endpoint} still describes another market than {marketId}");
                return null;
            }

            await Task.Delay(_capiLag, _time, cancellationToken);
        }
    }

    private void Report(string text)
    {
        _lastResult = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
