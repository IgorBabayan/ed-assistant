using System.Diagnostics;
using System.Globalization;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Plugins.MarketConnector.Inara;

/// <summary>What the last Inara upload did, for the Inara settings tab.</summary>
public interface IInaraStatus
{
    string? LastResult { get; }
    event EventHandler? Changed;
}

/// <summary>
/// EDMC's Inara plugin: keeps the commander's Inara profile (location, ship, credits, ranks,
/// statistics) current from the live journal. Inara asks apps not to call it often: events are
/// collected and uploaded together, no more than once every <see cref="MinInterval"/>; arrivals
/// and dockings go out as soon as that allows, anything else after a pause. A refused key stops
/// uploads until the settings change; an unreachable Inara is retried.
/// </summary>
internal sealed class InaraService : IPluginBackgroundService, IInaraStatus, IDisposable
{
    internal static readonly TimeSpan MaxEventAge = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);
    internal const int MaxBatch = 200;
    internal const int MaxPending = 2000;

    private readonly IPluginHost _host;
    private readonly IPluginSettings<InaraSettings> _settings;
    private readonly IInaraApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _flushDelay;
    private readonly TimeSpan _minInterval;
    private readonly TimeSpan _retryDelay;

    // Used on the journal watcher's thread only
    private readonly InaraJournal _journal = new();

    private readonly object _lock = new();
    private readonly List<InaraEvent> _pending = [];
    private bool _urgent;
    private DateTimeOffset? _waitingSince;
    private DateTimeOffset? _notBefore;

    private readonly SemaphoreSlim _wake = new(0);
    private volatile bool _paused;
    private volatile string? _lastResult;

    public InaraService(IPluginHost host, IPluginSettings<InaraSettings> settings, IInaraApi api)
        : this(host, settings, api, TimeProvider.System, TimeSpan.FromMinutes(1), MinInterval, TimeSpan.FromMinutes(2))
    {
    }

    internal InaraService(IPluginHost host, IPluginSettings<InaraSettings> settings, IInaraApi api,
        TimeProvider time, TimeSpan flushDelay, TimeSpan minInterval, TimeSpan retryDelay)
    {
        _host = host;
        _settings = settings;
        _api = api;
        _time = time;
        _flushDelay = flushDelay;
        _minInterval = minInterval;
        _retryDelay = retryDelay;
        _host.JournalLinesRead += OnLinesRead;
        _settings.Changed += OnSettingsChanged;
    }

    public string? LastResult => _lastResult;

    public event EventHandler? Changed;

    internal int PendingCount
    {
        get { lock (_lock) return _pending.Count; }
    }

    public void Dispose()
    {
        _host.JournalLinesRead -= OnLinesRead;
        _settings.Changed -= OnSettingsChanged;
    }

    private static bool IsSetUp(InaraSettings s) => s.Enabled && !string.IsNullOrWhiteSpace(s.ApiKey);

    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        var wanted = IsSetUp(_settings.Current) && !_paused;
        var now = _time.GetUtcNow();
        var added = false;

        foreach (var entry in batch.Entries)
        {
            if (!InaraJournal.Handles(entry.Event))
                continue;

            foreach (var e in _journal.Apply(entry.Event, entry.Line, wanted))
            {
                // Older lines are the journal catching up, not play happening now
                if (now - e.Timestamp > MaxEventAge)
                    continue;

                lock (_lock)
                {
                    _pending.Add(e);
                    if (_pending.Count > MaxPending)
                        _pending.RemoveRange(0, _pending.Count - MaxPending);
                    _urgent |= e.IsUrgent;
                    _waitingSince ??= now;
                }
                added = true;
            }
        }

        if (added)
            Wake();
    }

    private void OnSettingsChanged(object? sender, InaraSettings settings)
    {
        _paused = false;
        if (!IsSetUp(settings))
        {
            lock (_lock)
                Clear();
        }
        Wake();
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (NextWait() is { } wait)
                await _wake.WaitAsync(wait, cancellationToken);
            else
                await _wake.WaitAsync(cancellationToken);

            await FlushAsync(cancellationToken);
        }
    }

    /// <summary>Uploads what is due; one upload per call, as Inara asks for few requests.</summary>
    internal async Task FlushAsync(CancellationToken cancellationToken)
    {
        var settings = _settings.Current;
        if (!IsSetUp(settings) || _paused || TakeBatch() is not { } batch)
            return;

        var reply = await _api.SendAsync(new InaraUpload(batch[0].Commander, settings.ApiKey!.Trim(), batch), cancellationToken);
        var now = _time.GetUtcNow();
        var at = now.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);

        switch (reply.Outcome)
        {
            case EdsmOutcome.Sent:
                lock (_lock)
                    _notBefore = now + _minInterval;
                Report($"Sent {Events(batch.Count)} to Inara ({at}).");
                break;

            case EdsmOutcome.Refused:
                _paused = true;
                lock (_lock)
                    Clear();
                Report($"Inara refused the upload: {reply.Message} ({reply.Code}). Check the API key; nothing is sent until the settings change.");
                break;

            case EdsmOutcome.Rejected:
                lock (_lock)
                    _notBefore = now + _minInterval;
                Trace.WriteLine($"Market Connector: Inara rejected {batch.Count} events ({reply.Code}): {reply.Message}");
                Report($"Inara didn't accept {Events(batch.Count)}: {reply.Message} ({reply.Code}).");
                break;

            case EdsmOutcome.Failed:
                lock (_lock)
                {
                    _pending.InsertRange(0, batch);
                    if (_pending.Count > MaxPending)
                        _pending.RemoveRange(0, _pending.Count - MaxPending);
                    _notBefore = now + _retryDelay;
                    _waitingSince ??= now;
                }
                Report($"Inara couldn't be reached ({reply.Message}); {Events(PendingCount)} will be sent later.");
                break;
        }
    }

    private List<InaraEvent>? TakeBatch()
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_pending.Count == 0 || now < _notBefore ||
                !(_urgent || _pending.Count >= MaxBatch || now - _waitingSince >= _flushDelay))
                return null;

            var first = _pending[0];
            var count = 1;
            while (count < _pending.Count && count < MaxBatch && _pending[count].Commander == first.Commander)
                count++;

            var batch = _pending.GetRange(0, count);
            _pending.RemoveRange(0, count);
            _urgent = _pending.Any(e => e.IsUrgent);
            _waitingSince = _pending.Count == 0 ? null : now;
            return batch;
        }
    }

    private TimeSpan? NextWait()
    {
        lock (_lock)
        {
            if (_pending.Count == 0 || _paused)
                return null;

            var now = _time.GetUtcNow();
            var due = _urgent || _pending.Count >= MaxBatch ? now : (_waitingSince ?? now) + _flushDelay;
            if (_notBefore > due)
                due = _notBefore.Value;
            return due > now ? due - now : TimeSpan.Zero;
        }
    }

    private void Clear()
    {
        _pending.Clear();
        _urgent = false;
        _waitingSince = null;
        _notBefore = null;
    }

    private static string Events(int count) => count == 1 ? "1 event" : $"{count} events";

    private void Report(string text)
    {
        _lastResult = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
