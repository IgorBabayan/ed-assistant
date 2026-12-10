using System.Globalization;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;

namespace ED.Assistant.Plugins.GalaxyPlotter.Services;

/// <summary>What an import did, said to the commander.</summary>
public sealed record GalaxyImportResult(bool IsSuccess, string Message);

/// <summary>The imported Galaxy Plotter route: importing it, and ticking its systems off as they are visited.</summary>
public interface IGalaxyPlotterService
{
    GalaxyRoute? Current { get; }

    /// <summary>Raised (on any thread) when the route is imported, cleared or a system is ticked.</summary>
    event EventHandler? Changed;

    /// <summary>A Galaxy Plotter results link (https://spansh.co.uk/exact-plotter/results/…).</summary>
    Task<GalaxyImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default);

    void Clear();

    /// <summary>Ticks (or unticks) a system by hand.</summary>
    void SetVisited(string system, bool visited);
}

/// <summary>
/// Follows the host's live journal: arriving in a system of the route (FSDJump, CarrierJump, or
/// Location when the game loads) ticks it. Only those three events are parsed, and only a change of
/// system costs anything; the route is immutable, so every change is one new object saved in the
/// background. Registered as a background service so it listens from startup, page opened or not.
/// </summary>
internal sealed class GalaxyPlotterService : IGalaxyPlotterService, IPluginBackgroundService, IDisposable
{
    internal static readonly string[] ArrivalEvents = ["FSDJump", "CarrierJump", "Location"];

    /// <summary>The only field read from an arrival event.</summary>
    internal sealed class Arrival
    {
        public string? StarSystem { get; set; }
    }

    private readonly IGalaxyRouteStore _store;
    private readonly IGalaxyPlotterClient _spansh;
    private readonly IDisposable[] _subscriptions;
    private readonly Lock _lock = new();
    private GalaxyRoute? _current;
    private string? _here;

    public GalaxyPlotterService(IGalaxyRouteStore store, IGalaxyPlotterClient spansh, IPluginHost host)
    {
        _store = store;
        _spansh = spansh;
        _current = store.Load();
        _subscriptions = new IDisposable[ArrivalEvents.Length];
        for (var i = 0; i < ArrivalEvents.Length; i++)
            _subscriptions[i] = host.OnJournalEvent<Arrival>(ArrivalEvents[i], arrival => Arrive(arrival.StarSystem));
    }

    public GalaxyRoute? Current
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

    public async Task<GalaxyImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
    {
        if (!GalaxyPlotterFormat.TryParseLink(link, out var job))
            return new GalaxyImportResult(false, "Paste the link of a Spansh Galaxy Plotter results page, like https://spansh.co.uk/exact-plotter/results/…");

        byte[] json;
        try
        {
            json = await _spansh.GetResultsAsync(job, cancellationToken);
        }
        catch (GalaxyPlotterException ex)
        {
            return new GalaxyImportResult(false, ex.Message);
        }

        if (!GalaxyPlotterFormat.TryParseResults(json, out var jumps, out var error))
            return new GalaxyImportResult(false, error);

        return Use(new GalaxyRoute(RouteName(jumps), link.Trim(), DateTime.UtcNow, jumps));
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

    public void SetVisited(string system, bool visited) => Update(r => r.WithVisited(system, visited));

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
        Update(r => r.WithVisited(system));
    }

    private GalaxyImportResult Use(GalaxyRoute route)
    {
        lock (_lock)
        {
            // Already in one of its systems (usually the start): that one counts as visited
            if (_here is not null)
                route = route.WithVisited(_here);
            _current = route;
            _store.Save(route);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return new GalaxyImportResult(true,
            $"Imported {Plural(route.Jumps.Count, "system")}: {Plural(route.RefuelCount, "refuel stop")}, {Plural(route.NeutronCount, "neutron star")}.");
    }

    private void Update(Func<GalaxyRoute, GalaxyRoute> change)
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

    /// <summary>"Sol → Colonia": where the route starts and ends.</summary>
    internal static string RouteName(IReadOnlyList<GalaxyJump> jumps) =>
        jumps.Count == 1 ? jumps[0].System : $"{jumps[0].System} → {jumps[^1].System}";

    internal static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"1 system", "1,200 systems".</summary>
    internal static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Count(count)} {noun}s";
}
