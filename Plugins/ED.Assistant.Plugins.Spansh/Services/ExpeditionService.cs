using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Plugins.Spansh.Services;

/// <summary>What an import did, said to the commander.</summary>
public sealed record ImportResult(bool IsSuccess, string Message);

/// <summary>The imported Spansh route: importing it, and ticking its stops off as they are visited.</summary>
public interface IExpeditionService
{
    Expedition? Current { get; }

    /// <summary>Raised (on any thread) when the route is imported, cleared or a stop is ticked.</summary>
    event EventHandler? Changed;

    /// <summary>A Spansh results link (Road to Riches, Exomastery, neutron plotter...).</summary>
    Task<ImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default);

    /// <summary>A CSV exported from Spansh.</summary>
    Task<ImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default);

    void Clear();

    /// <summary>Ticks (or unticks) a stop by hand.</summary>
    void SetVisited(string system, bool visited);
}

/// <summary>
/// Follows the host's live journal: arriving in a stop (FSDJump, CarrierJump, or Location when
/// the game loads) ticks it. Only those three events are parsed, and only a change of system costs
/// anything; the route is immutable, so every change is one new object saved in the background.
/// Registered as a background service so it listens from startup, page opened or not.
/// </summary>
internal sealed class ExpeditionService : IExpeditionService, IPluginBackgroundService, IDisposable
{
    // Spansh CSVs of even long routes are well under this
    private const long MaxFileSize = 20 << 20;

    internal static readonly string[] ArrivalEvents = ["FSDJump", "CarrierJump", "Location"];

    /// <summary>The only field read from an arrival event.</summary>
    internal sealed class Arrival
    {
        public string? StarSystem { get; set; }
    }

    private readonly IExpeditionStore _store;
    private readonly ISpanshClient _spansh;
    private readonly IDisposable[] _subscriptions;
    private readonly Lock _lock = new();
    private Expedition? _current;
    private string? _here;

    public ExpeditionService(IExpeditionStore store, ISpanshClient spansh, IPluginHost host)
    {
        _store = store;
        _spansh = spansh;
        _current = store.Load();
        _subscriptions = ArrivalEvents
            .Select(name => host.OnJournalEvent<Arrival>(name, arrival => Arrive(arrival.StarSystem)))
            .ToArray();
    }

    public Expedition? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public event EventHandler? Changed;

    // Listening starts in the constructor; the host only has to create the service at startup
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
        foreach (var subscription in _subscriptions)
            subscription.Dispose();
    }

    public async Task<ImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
    {
        if (!SpanshFormat.TryParseLink(link, out var job, out var hint))
            return new ImportResult(false, "Paste the link of a Spansh results page, like https://spansh.co.uk/riches/results/…");

        string json;
        try
        {
            json = await _spansh.GetResultsAsync(job, cancellationToken);
        }
        catch (SpanshException ex)
        {
            return new ImportResult(false, ex.Message);
        }

        if (!SpanshFormat.TryParseResults(json, hint, out var kind, out var stops, out var error))
            return new ImportResult(false, error);

        return Use(new Expedition($"{Expedition.KindName(kind)} · {stops.Count} systems", kind, link.Trim(), DateTime.UtcNow, stops));
    }

    public async Task<ImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default)
    {
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return new ImportResult(false, "The file doesn't exist any more.");
            if (info.Length > MaxFileSize)
                return new ImportResult(false, "The file is too big for a Spansh route.");
            text = await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ImportResult(false, $"The file can't be read: {ex.Message}");
        }

        if (!SpanshFormat.TryParseCsv(text, out var kind, out var stops, out var error))
            return new ImportResult(false, error);

        return Use(new Expedition(Path.GetFileNameWithoutExtension(path), kind, path, DateTime.UtcNow, stops));
    }

    public void Clear()
    {
        lock (_lock)
        {
            if (_current is null)
                return;
            _current = null;
            _store.Save(null);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetVisited(string system, bool visited) => Update(e => e.WithVisited(system, visited));

    /// <summary>The journal says we are in <paramref name="system"/>. Called on the journal watcher's thread.</summary>
    internal void Arrive(string? system)
    {
        if (string.IsNullOrEmpty(system))
            return;

        lock (_lock)
        {
            // Location repeats the system we jumped to: nothing to do
            if (string.Equals(system, _here, StringComparison.OrdinalIgnoreCase))
                return;
            _here = system;
        }
        Update(e => e.WithVisited(system));
    }

    private ImportResult Use(Expedition expedition)
    {
        lock (_lock)
        {
            // Already in one of its systems: that stop counts as visited
            if (_here is not null)
                expedition = expedition.WithVisited(_here);
            _current = expedition;
            _store.Save(expedition);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return new ImportResult(true, $"Imported {expedition.Stops.Count} systems.");
    }

    private void Update(Func<Expedition, Expedition> change)
    {
        lock (_lock)
        {
            if (_current is null)
                return;
            var changed = change(_current);
            if (ReferenceEquals(changed, _current))
                return;
            _current = changed;
            _store.Save(changed);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
