using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Plugins.MarketConnector.Services;

/// <summary>
/// EDDN's system, body and scan data (Settings → EDDN → "Send system and scan data"): follows the
/// journal as the game writes it, turns the lines EDDN wants into messages (<see cref="EddnJournal"/>)
/// and hands them to the outbox, which sends them in order. Only play happening now is sent:
/// lines older than <see cref="MaxEventAge"/> are the journal catching up.
/// </summary>
internal sealed class SystemDataService : IPluginBackgroundService, IDisposable
{
    internal static readonly TimeSpan MaxEventAge = TimeSpan.FromMinutes(5);

    private readonly IPluginHost _host;
    private readonly IPluginSettings<EddnSettings> _settings;
    private readonly IEddnOutbox _outbox;
    private readonly TimeProvider _time;

    // Used on the journal watcher's thread only
    private readonly EddnJournal _journal = new();
    private readonly List<EddnJournalMessage> _messages = [];

    public SystemDataService(IPluginHost host, IPluginSettings<EddnSettings> settings, IEddnOutbox outbox)
        : this(host, settings, outbox, TimeProvider.System)
    {
    }

    internal SystemDataService(IPluginHost host, IPluginSettings<EddnSettings> settings, IEddnOutbox outbox, TimeProvider time)
    {
        _host = host;
        _settings = settings;
        _outbox = outbox;
        _time = time;
        _host.JournalLinesRead += OnLinesRead;
    }

    internal EddnJournal Journal => _journal;

    /// <summary>Nothing to run: the work happens as lines arrive, and the outbox sends.</summary>
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose() => _host.JournalLinesRead -= OnLinesRead;

    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        var wanted = _settings.Current.SendSystemData;
        foreach (var entry in batch.Entries)
            _journal.Apply(entry.Event, entry.Line, wanted, _messages);

        if (_messages.Count > 0)
        {
            var now = _time.GetUtcNow();
            foreach (var message in _messages)
            {
                if (now - message.Timestamp <= MaxEventAge)
                    _outbox.Enqueue(message.Message);
            }
            _messages.Clear();
        }

        _outbox.SetDocked(_journal.IsDocked);
    }
}
