using System.Diagnostics;
using System.Globalization;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Plugins.MarketConnector.Edsm;

/// <summary>What the last EDSM upload did, for the EDSM settings tab.</summary>
public interface IEdsmStatus
{
    string? LastResult { get; }
    event EventHandler? Changed;
}

/// <summary>
/// EDMC's EDSM plugin: sends the flight log and commander status to EDSM as the game writes them.
/// Events are collected and uploaded together, right away after a jump, arrival or docking
/// (so EDSM's position stays current) and otherwise after a short pause. Only events of the
/// commander set up in Settings → EDSM, played live (not read back from old journals), are sent.
/// A refused API key stops uploads until the settings change; an unreachable EDSM is retried.
/// </summary>
internal sealed class EdsmJournalService : IPluginBackgroundService, IEdsmStatus, IDisposable
{
    /// <summary>Older lines are the journal catching up, not play happening now.</summary>
    internal static readonly TimeSpan MaxEventAge = TimeSpan.FromMinutes(5);

    internal const int MaxBatch = 100;

    /// <summary>While EDSM is unreachable, the oldest events beyond this are dropped.</summary>
    internal const int MaxPending = 2000;

    private readonly IPluginHost _host;
    private readonly IPluginSettings<EdsmSettings> _settings;
    private readonly IEdsmApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _flushDelay;
    private readonly TimeSpan _retryDelay;

    // Used on the journal watcher's thread only
    private readonly EdsmJournal _journal = new();
    private string? _mismatch;

    private readonly object _lock = new();
    private readonly List<EdsmEvent> _pending = [];
    private bool _urgent;
    private DateTimeOffset? _waitingSince;
    private DateTimeOffset? _retryAt;

    private readonly SemaphoreSlim _wake = new(0);
    private volatile bool _paused;
    private volatile bool _discardWanted = true;
    private volatile string? _lastResult;

    public EdsmJournalService(IPluginHost host, IPluginSettings<EdsmSettings> settings, IEdsmApi api)
        : this(host, settings, api, TimeProvider.System, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(1))
    {
    }

    internal EdsmJournalService(IPluginHost host, IPluginSettings<EdsmSettings> settings, IEdsmApi api,
        TimeProvider time, TimeSpan flushDelay, TimeSpan retryDelay)
    {
        _host = host;
        _settings = settings;
        _api = api;
        _time = time;
        _flushDelay = flushDelay;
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

    private static bool IsSetUp(EdsmSettings s) =>
        s.Enabled && !string.IsNullOrWhiteSpace(s.CommanderName) && !string.IsNullOrWhiteSpace(s.ApiKey);

    /// <summary>On the journal watcher's thread: follows the game, queues what is to be sent.</summary>
    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        var settings = _settings.Current;
        var wanted = IsSetUp(settings) && !_paused;
        var now = _time.GetUtcNow();
        var added = false;

        foreach (var entry in batch.Entries)
        {
            if (_journal.Apply(entry.Event, entry.Line, wanted) is not { } e || now - e.Timestamp > MaxEventAge)
                continue;

            // Never post another commander's log to this EDSM account
            if (!string.Equals(e.Commander, settings.CommanderName?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                if (_mismatch != e.Commander)
                {
                    _mismatch = e.Commander;
                    Report($"Playing CMDR {e.Commander}, but EDSM is set up for CMDR {settings.CommanderName}: flight log not sent.");
                }
                continue;
            }

            _mismatch = null;
            lock (_lock)
            {
                _pending.Add(e);
                if (_pending.Count > MaxPending)
                    _pending.RemoveRange(0, _pending.Count - MaxPending);
                _urgent |= EdsmJournal.IsTrigger(e.EventName);
                _waitingSince ??= now;
            }
            added = true;
        }

        if (added)
            Wake();
    }

    private void OnSettingsChanged(object? sender, EdsmSettings settings)
    {
        // New name or key: try again; switched off: forget what was waiting
        _paused = false;
        _discardWanted = true;
        _mismatch = null;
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

    /// <summary>Uploads every batch that is due; stops at the first one EDSM couldn't take.</summary>
    internal async Task FlushAsync(CancellationToken cancellationToken)
    {
        var settings = _settings.Current;
        if (!IsSetUp(settings) || _paused)
            return;

        if (_discardWanted)
        {
            _discardWanted = false;
            _journal.SetDiscarded(await _api.GetDiscardedAsync(cancellationToken));
        }

        while (TakeBatch() is { } batch)
        {
            var first = batch[0];
            var reply = await _api.SendAsync(new EdsmUpload(settings.CommanderName!.Trim(), settings.ApiKey!.Trim(),
                first.GameVersion, first.GameBuild, [.. batch.Select(e => e.Message)]), cancellationToken);

            var at = _time.GetUtcNow().ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
            switch (reply.Outcome)
            {
                case EdsmOutcome.Sent:
                    lock (_lock)
                        _retryAt = null;
                    Report($"Sent {Events(batch.Count)} to EDSM ({at}).");
                    break;

                case EdsmOutcome.Refused:
                    _paused = true;
                    lock (_lock)
                        Clear();
                    Report($"EDSM refused the upload: {reply.Message} ({reply.Code}). Check the commander name and API key; " +
                           "nothing is sent until the settings change.");
                    return;

                case EdsmOutcome.Rejected:
                    Trace.WriteLine($"Market Connector: EDSM rejected {batch.Count} events ({reply.Code}): {reply.Message}");
                    Report($"EDSM didn't accept {Events(batch.Count)}: {reply.Message} ({reply.Code}).");
                    break;

                case EdsmOutcome.Failed:
                    lock (_lock)
                    {
                        _pending.InsertRange(0, batch);
                        if (_pending.Count > MaxPending)
                            _pending.RemoveRange(0, _pending.Count - MaxPending);
                        _retryAt = _time.GetUtcNow() + _retryDelay;
                        _waitingSince ??= _time.GetUtcNow();
                    }
                    Report($"EDSM couldn't be reached ({reply.Message}); {Events(PendingCount)} will be sent later.");
                    return;
            }
        }
    }

    /// <summary>The oldest events of one session, if they are due: urgent, a full batch, or waited long enough.</summary>
    private List<EdsmEvent>? TakeBatch()
    {
        lock (_lock)
        {
            var now = _time.GetUtcNow();
            if (_pending.Count == 0 || now < _retryAt ||
                !(_urgent || _pending.Count >= MaxBatch || now - _waitingSince >= _flushDelay))
                return null;

            var first = _pending[0];
            var count = 1;
            while (count < _pending.Count && count < MaxBatch && _pending[count].SameSession(first))
                count++;

            var batch = _pending.GetRange(0, count);
            _pending.RemoveRange(0, count);
            if (_pending.Count == 0)
            {
                _urgent = false;
                _waitingSince = null;
            }
            return batch;
        }
    }

    /// <summary>How long until something is due; null when nothing waits.</summary>
    private TimeSpan? NextWait()
    {
        lock (_lock)
        {
            if (_pending.Count == 0 || _paused)
                return null;

            var now = _time.GetUtcNow();
            var due = _urgent || _pending.Count >= MaxBatch ? now : (_waitingSince ?? now) + _flushDelay;
            if (_retryAt > due)
                due = _retryAt.Value;
            return due > now ? due - now : TimeSpan.Zero;
        }
    }

    private void Clear()
    {
        _pending.Clear();
        _urgent = false;
        _waitingSince = null;
        _retryAt = null;
    }

    private static string Events(int count) => count == 1 ? "1 event" : $"{count} events";

    private void Report(string text)
    {
        _lastResult = text;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
