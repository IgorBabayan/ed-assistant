using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Plugins.MarketConnector.Carrier;

/// <summary>The commander's fleet carrier from Frontier, for the Fleet Carrier page.</summary>
public interface ICarrierData
{
    /// <summary>The last carrier read (kept between runs); null before the first.</summary>
    FleetCarrier? Current { get; }

    /// <summary>What the last request did, or why none was made.</summary>
    string? LastResult { get; }

    bool IsSignedIn { get; }

    /// <summary>Raised (any thread) when <see cref="Current"/> or <see cref="LastResult"/> changes.</summary>
    event EventHandler? Changed;

    /// <summary>Asks Frontier now, unless asked within <see cref="CarrierDataService.ManualCooldown"/>.</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads /fleetcarrier from Frontier's Companion API, as EDMC does: when the carrier management
/// screen opens (CarrierStats) or a carrier is bought (CarrierBuy), at most every
/// <see cref="AutoCooldown"/>, and when the commander asks. Frontier's answer is large and slow,
/// so it is never asked in a loop; the last one is saved next to the plugin's settings.
/// </summary>
internal sealed class CarrierDataService : ICarrierData, IPluginBackgroundService, IDisposable
{
    internal const string FileName = "fleetcarrier.json";
    internal static readonly TimeSpan AutoCooldown = TimeSpan.FromMinutes(15);
    internal static readonly TimeSpan ManualCooldown = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan MaxEventAge = TimeSpan.FromMinutes(2);

    private readonly IPluginHost _host;
    private readonly IFrontierSession _session;
    private readonly ICapiClient _capi;
    private readonly string _cachePath;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0);

    private volatile FleetCarrier? _current;
    private volatile string? _lastResult;
    private DateTimeOffset? _lastRequest;

    public CarrierDataService(IPluginHost host, IFrontierSession session, ICapiClient capi, IPluginContext context)
        : this(host, session, capi, Path.Combine(context.DataDirectory, FileName), TimeProvider.System)
    {
    }

    internal CarrierDataService(IPluginHost host, IFrontierSession session, ICapiClient capi, string cachePath, TimeProvider time)
    {
        _host = host;
        _session = session;
        _capi = capi;
        _cachePath = cachePath;
        _time = time;
        _host.JournalLinesRead += OnLinesRead;
        _session.Changed += OnSessionChanged;
    }

    public FleetCarrier? Current => _current;
    public string? LastResult => _lastResult;
    public bool IsSignedIn => _session.IsSignedIn;

    public event EventHandler? Changed;

    public void Dispose()
    {
        _host.JournalLinesRead -= OnLinesRead;
        _session.Changed -= OnSessionChanged;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        LoadCache();
        while (true)
        {
            await _wake.WaitAsync(cancellationToken);
            await RequestAsync(AutoCooldown, cancellationToken);
        }
    }

    public Task RefreshAsync(CancellationToken cancellationToken = default) => RequestAsync(ManualCooldown, cancellationToken);

    private void OnSessionChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>On the journal watcher's thread: only notes that the carrier is worth asking about.</summary>
    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        foreach (var entry in batch.Entries)
        {
            if (entry.Event is not ("CarrierStats" or "CarrierBuy"))
                continue;
            if (Timestamp(entry.Line) is { } at && _time.GetUtcNow() - at <= MaxEventAge)
            {
                if (_wake.CurrentCount == 0)
                    _wake.Release();
                return;
            }
        }
    }

    private static DateTimeOffset? Timestamp(string line)
    {
        try
        {
            return JsonNode.Parse(line)?["timestamp"] is JsonValue stamp && stamp.TryGetValue<DateTimeOffset>(out var at) ? at : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    internal async Task RequestAsync(TimeSpan cooldown, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = _time.GetUtcNow();
            if (!_session.IsSignedIn)
            {
                Report("Sign in to Frontier (Settings → Frontier) to read your fleet carrier.");
                return;
            }

            if (now - _lastRequest < cooldown)
            {
                var next = (_lastRequest!.Value + cooldown).ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
                Report($"Frontier was asked a moment ago; the carrier can be read again at {next}.");
                return;
            }

            _lastRequest = now;
            JsonObject? data;
            try
            {
                data = await _capi.GetAsync(Galaxy.Live, CapiClient.FleetCarrier, cancellationToken);
            }
            catch (Exception ex) when (ex is CapiException or FrontierAuthException)
            {
                Report($"Fleet carrier not read: {ex.Message}");
                return;
            }

            var at = now.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
            if (data is null || FleetCarrier.From(data, now) is not { } carrier)
            {
                Report(data is null ? "Signed out of Frontier." : $"Frontier says this account has no fleet carrier ({at}).");
                return;
            }

            _current = carrier;
            Save(data, now);
            Report($"Read from Frontier at {at}.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath))
                return;
            var retrieved = new DateTimeOffset(File.GetLastWriteTimeUtc(_cachePath), TimeSpan.Zero);
            if (JsonNode.Parse(File.ReadAllText(_cachePath)) is JsonObject data && FleetCarrier.From(data, retrieved) is { } carrier)
            {
                _current = carrier;
                Report($"Last read from Frontier on {retrieved.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Trace.WriteLine($"Market Connector: saved fleet carrier not read: {ex.Message}");
        }
    }

    private void Save(JsonObject data, DateTimeOffset retrieved)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var temp = _cachePath + ".tmp";
            File.WriteAllText(temp, data.ToJsonString());
            File.Move(temp, _cachePath, overwrite: true);
            File.SetLastWriteTimeUtc(_cachePath, retrieved.UtcDateTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Market Connector: fleet carrier not saved: {ex.Message}");
        }
    }

    private void Report(string text)
    {
        _lastResult = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
