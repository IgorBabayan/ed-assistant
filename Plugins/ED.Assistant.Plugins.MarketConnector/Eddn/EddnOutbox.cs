using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Plugins.MarketConnector.Eddn;

/// <summary>Messages waiting for EDDN: sent in order, retried while EDDN can't be reached.</summary>
public interface IEddnOutbox
{
    void Enqueue(JsonObject message);

    /// <summary>The commander docked or left: with "Delay sending until docked" on, docking sends what waits.</summary>
    void SetDocked(bool docked);
}

/// <summary>What the outbox last did, for the EDDN settings tab.</summary>
public interface IEddnStatus
{
    string? LastResult { get; }

    /// <summary>Messages not sent yet.</summary>
    int Pending { get; }

    event EventHandler? Changed;
}

/// <summary>
/// EDMC's replay queue: messages go to EDDN in the order they were made, one at a time. When EDDN
/// can't be reached the message stays first and the queue is tried again a minute later; while
/// anything waits, the queue is kept in the plugin's data folder (as JSON), so it survives a
/// restart and is sent at the next start. When everything is sent the file is removed: a working
/// connection never touches the disk. "Delay sending until docked" holds system data until the next
/// docking; switching a kind of data off in Settings drops what of it still waits.
/// </summary>
internal sealed class EddnOutbox : IPluginBackgroundService, IEddnOutbox, IEddnStatus, IDisposable
{
    internal const string FileName = "eddn-queue.json";

    /// <summary>While EDDN is unreachable the oldest messages beyond this are dropped.</summary>
    internal const int MaxPending = 500;

    private static readonly HashSet<string> StationSchemas = new(StringComparer.Ordinal)
    {
        EddnMessages.CommoditySchema, EddnMessages.OutfittingSchema, EddnMessages.ShipyardSchema
    };

    private readonly IEddnSender _sender;
    private readonly IPluginSettings<EddnSettings> _settings;
    private readonly string? _path;
    private readonly TimeProvider _time;
    private readonly TimeSpan _retryDelay;

    private readonly object _lock = new();
    private readonly List<JsonObject> _pending = [];
    private DateTimeOffset? _retryAt;
    private bool _dirty;
    private bool _fileExists;

    private readonly SemaphoreSlim _wake = new(0);
    private volatile bool _docked;
    private volatile string? _lastResult;

    /// <param name="sender">Should try once: the outbox does the retrying.</param>
    /// <param name="path">Where waiting messages are kept; null keeps them in memory only.</param>
    public EddnOutbox(IEddnSender sender, IPluginSettings<EddnSettings> settings, string? path)
        : this(sender, settings, path, TimeProvider.System, TimeSpan.FromMinutes(1))
    {
    }

    internal EddnOutbox(IEddnSender sender, IPluginSettings<EddnSettings> settings, string? path,
        TimeProvider time, TimeSpan retryDelay)
    {
        _sender = sender;
        _settings = settings;
        _path = path;
        _time = time;
        _retryDelay = retryDelay;
        Load();
        _settings.Changed += OnSettingsChanged;
    }

    public string? LastResult => _lastResult;

    public int Pending
    {
        get { lock (_lock) return _pending.Count; }
    }

    public event EventHandler? Changed;

    internal bool IsDocked => _docked;

    public void Dispose() => _settings.Changed -= OnSettingsChanged;

    public void Enqueue(JsonObject message)
    {
        lock (_lock)
        {
            _pending.Add(message);
            if (_pending.Count > MaxPending)
                _pending.RemoveRange(0, _pending.Count - MaxPending);
            _dirty = true;
        }
        Wake();
    }

    public void SetDocked(bool docked)
    {
        if (_docked == docked)
            return;
        _docked = docked;
        if (docked)
            Wake();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            // First pass right away: what was kept from the last run goes now
            await FlushAsync(cancellationToken);

            if (NextWait() is { } wait)
                await _wake.WaitAsync(wait, cancellationToken);
            else
                await _wake.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Sends what is due, in order; stops at the first message EDDN couldn't take. Saves what is left.</summary>
    internal async Task FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            var sent = 0;
            var rejected = 0;
            while (Next() is { } message)
            {
                var result = await _sender.SendAsync(message, cancellationToken);
                if (result == EddnResult.Failed)
                {
                    int waiting;
                    lock (_lock)
                    {
                        _retryAt = _time.GetUtcNow() + _retryDelay;
                        waiting = _pending.Count;
                    }
                    Report($"EDDN couldn't be reached: {Messages(waiting)} waiting, trying again at {At(_time.GetUtcNow() + _retryDelay)}.");
                    return;
                }

                lock (_lock)
                {
                    // Trimming may have dropped it already
                    if (_pending.Count > 0 && ReferenceEquals(_pending[0], message))
                        _pending.RemoveAt(0);
                    _retryAt = null;
                    _dirty = true;
                }

                if (result == EddnResult.Sent)
                    sent++;
                else
                    rejected++;
            }

            if (sent > 0 || rejected > 0)
            {
                Report($"Sent {Messages(sent)} to EDDN ({At(_time.GetUtcNow())})" +
                       (rejected > 0 ? $"; EDDN refused {Messages(rejected)}." : "."));
            }
            else if (IsHeldUntilDocked(out var held))
            {
                Report($"{Messages(held)} waiting until you dock.");
            }
        }
        finally
        {
            Save();
        }
    }

    /// <summary>
    /// The first message, if it is due: not waiting for a retry, nor for docking. Messages of a
    /// kind switched off in Settings are dropped on the way.
    /// </summary>
    private JsonObject? Next()
    {
        var settings = _settings.Current;
        lock (_lock)
        {
            while (_pending.Count > 0)
            {
                if (_time.GetUtcNow() < _retryAt)
                    return null;

                var message = _pending[0];
                var isStation = IsStation(message);
                if (isStation ? !settings.SendStationData : !settings.SendSystemData)
                {
                    _pending.RemoveAt(0);
                    _dirty = true;
                    continue;
                }

                // Station data is read at the station: never held. System data waits for a docking.
                return isStation || !settings.DelayUntilDocked || _docked ? message : null;
            }
            return null;
        }
    }

    private bool IsHeldUntilDocked(out int held)
    {
        lock (_lock)
            held = _pending.Count;
        return held > 0 && _settings.Current.DelayUntilDocked && !_docked;
    }

    /// <summary>How long until a retry is due; null when only new messages, a docking or settings can wake it.</summary>
    private TimeSpan? NextWait()
    {
        lock (_lock)
        {
            if (_pending.Count == 0 || _retryAt is not { } retryAt)
                return null;
            var now = _time.GetUtcNow();
            return retryAt > now ? retryAt - now : TimeSpan.Zero;
        }
    }

    internal static bool IsStation(JsonObject message) =>
        message["$schemaRef"] is JsonValue schema && schema.TryGetValue<string>(out var name) && StationSchemas.Contains(name);

    private void OnSettingsChanged(object? sender, EddnSettings settings) => Wake();

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
            return;

        try
        {
            var saved = JsonSerializer.Deserialize<List<JsonObject?>>(File.ReadAllText(_path)) ?? [];
            lock (_lock)
                _pending.AddRange(saved.OfType<JsonObject>().TakeLast(MaxPending));
            _fileExists = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine($"Market Connector: EDDN queue {_path} not read: {ex.Message}");
        }
    }

    /// <summary>Keeps what waits on disk; removes the file once nothing does. Only when the queue changed.</summary>
    private void Save()
    {
        if (_path is null)
            return;

        string? json;
        lock (_lock)
        {
            if (!_dirty)
                return;
            _dirty = false;
            if (_pending.Count == 0)
            {
                if (!_fileExists)
                    return;
                json = null;
            }
            else
            {
                var text = new StringBuilder("[");
                for (var i = 0; i < _pending.Count; i++)
                {
                    if (i > 0)
                        text.Append(',');
                    text.Append(_pending[i].ToJsonString());
                }
                json = text.Append(']').ToString();
            }
        }

        try
        {
            if (json is null)
            {
                File.Delete(_path);
                _fileExists = false;
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
            _fileExists = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Market Connector: EDDN queue {_path} not saved: {ex.Message}");
        }
    }

    private static string Messages(int count) => count == 1 ? "1 message" : $"{count.ToString(CultureInfo.CurrentCulture)} messages";

    private static string At(DateTimeOffset time) => time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

    private void Report(string text)
    {
        if (text == _lastResult)
            return;
        _lastResult = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
