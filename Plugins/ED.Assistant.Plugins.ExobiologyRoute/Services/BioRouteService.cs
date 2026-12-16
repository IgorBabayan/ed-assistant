using System.Globalization;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;

namespace ED.Assistant.Plugins.ExobiologyRoute.Services;

/// <summary>What an import did, said to the commander.</summary>
public sealed record BioImportResult(bool IsSuccess, string Message);

/// <summary>The imported Spansh body search: importing it, and marking its planets visited.</summary>
public interface IBioRouteService
{
    BioRoute? Current { get; }

    /// <summary>Raised (on any thread) when a route is imported or cleared, or a planet is marked.</summary>
    event EventHandler? Changed;

    /// <summary>A Spansh body search link (https://spansh.co.uk/bodies/search/…).</summary>
    Task<BioImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default);

    /// <summary>A CSV exported from a Spansh body search.</summary>
    Task<BioImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default);

    void Clear();

    /// <summary>Marks a planet visited (or not) by hand.</summary>
    void SetVisited(string body, bool visited);

    /// <summary>Marks several planets visited (in their order) or not at once: one change, one save.</summary>
    void SetVisited(IReadOnlyCollection<string> bodies, bool visited);
}

/// <summary>
/// Imports a body search: the saved search is recalled, then its pages are fetched at once (a few
/// large pages, not many small ones) up to <see cref="MaxPlanets"/>, nearest first as Spansh sorts
/// them. Landing on a planet of the route (the journal's Touchdown) marks it visited; only that
/// event is parsed. The route is immutable: every change is one new object, saved in the
/// background. Registered as a background service so it listens from startup, page opened or not.
/// </summary>
internal sealed class BioRouteService : IBioRouteService, IPluginBackgroundService, IDisposable
{
    internal const string TouchdownEvent = "Touchdown";

    /// <summary>The only fields read from a Touchdown.</summary>
    internal sealed class Touchdown
    {
        public string? Body { get; set; }
        public bool PlayerControlled { get; set; } = true;
    }

    /// <summary>Spansh counts up to 10,000 matches; the nearest few thousand are a route's worth and load in seconds.</summary>
    internal const int MaxPlanets = 2000;

    /// <summary>Bodies per request: a 500-body page is about 1.7 MB of JSON.</summary>
    internal const int PageSize = 500;

    // Spansh stops counting here: the search has at least this many bodies
    private const int SpanshCountLimit = 10_000;

    // Body search CSVs are a few hundred bytes a row
    private const long MaxFileSize = 20 << 20;

    private readonly IBioRouteStore _store;
    private readonly ISpanshBodiesClient _spansh;
    private readonly IDisposable _subscription;
    private readonly Lock _lock = new();
    private BioRoute? _current;

    public BioRouteService(IBioRouteStore store, ISpanshBodiesClient spansh, IPluginHost host)
    {
        _store = store;
        _spansh = spansh;
        _current = store.Load();
        _subscription = host.OnJournalEvent<Touchdown>(TouchdownEvent, touchdown =>
        {
            // A ship sent down on its own (recalled, dismissed) is no visit
            if (touchdown.PlayerControlled)
                Land(touchdown.Body);
        });
    }

    // Listening starts in the constructor; the host only has to create the service at startup
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose() => _subscription.Dispose();

    public BioRoute? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public event EventHandler? Changed;

    public async Task<BioImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
    {
        if (!SpanshBodiesFormat.TryParseLink(link, out var reference))
            return new BioImportResult(false, "Paste the link of a Spansh body search, like https://spansh.co.uk/bodies/search/…");

        List<BioPlanet> planets;
        int count;
        try
        {
            var recall = await _spansh.RecallAsync(reference, cancellationToken);
            if (!SpanshBodiesFormat.TryParseRecall(recall, out var search, out count, out var first, out var error))
                return new BioImportResult(false, error);

            var wanted = Math.Min(count, MaxPlanets);
            planets = first.Count >= wanted
                // A small search comes whole with the recall
                ? Distinct(first, wanted)
                : Distinct(await FetchPagesAsync(search, wanted, cancellationToken), wanted);
        }
        catch (SpanshBodiesException ex)
        {
            return new BioImportResult(false, ex.Message);
        }

        if (planets.Count == 0)
            return new BioImportResult(false, "The Spansh search found no planets.");

        var name = $"Body search · {Count(planets.Count)} planets";
        var result = Use(new BioRoute(name, link.Trim(), DateTime.UtcNow, planets, knowsCollected: true));
        return count > planets.Count
            ? result with
            {
                Message = $"{result.Message} Spansh found {Count(count)}{(count >= SpanshCountLimit ? "+" : string.Empty)}: " +
                          $"only the first {Count(planets.Count)} are imported. Narrow the search on Spansh for the rest."
            }
            : result;
    }

    /// <summary>Every page at once; each is parsed as it arrives, then they are joined in page order.</summary>
    private async Task<IEnumerable<BioPlanet>> FetchPagesAsync(string search, int wanted, CancellationToken cancellationToken)
    {
        var pages = (wanted + PageSize - 1) / PageSize;
        var tasks = new Task<IReadOnlyList<BioPlanet>>[pages];
        for (var page = 0; page < pages; page++)
        {
            var request = SpanshBodiesFormat.PageRequest(search, page, PageSize);
            tasks[page] = FetchPageAsync(request, cancellationToken);
        }

        var results = await Task.WhenAll(tasks);
        return results.SelectMany(p => p);
    }

    private async Task<IReadOnlyList<BioPlanet>> FetchPageAsync(string request, CancellationToken cancellationToken) =>
        SpanshBodiesFormat.ParsePage(await _spansh.SearchAsync(request, cancellationToken));

    /// <summary>The first <paramref name="limit"/> bodies, each once (a body shifting between pages mid-import is not repeated).</summary>
    private static List<BioPlanet> Distinct(IEnumerable<BioPlanet> planets, int limit)
    {
        var list = new List<BioPlanet>(Math.Min(limit, MaxPlanets));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var planet in planets)
        {
            if (list.Count >= limit)
                break;
            if (seen.Add(planet.Body))
                list.Add(planet);
        }
        return list;
    }

    public async Task<BioImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default)
    {
        string text;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return new BioImportResult(false, "The file doesn't exist any more.");
            if (info.Length > MaxFileSize)
                return new BioImportResult(false, "The file is too big for a Spansh body search.");
            text = await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BioImportResult(false, $"The file can't be read: {ex.Message}");
        }

        if (!SpanshBodiesFormat.TryParseCsv(text, out var planets, out var knowsCollected, out var error))
            return new BioImportResult(false, error);

        var result = Use(new BioRoute(Path.GetFileNameWithoutExtension(path), path, DateTime.UtcNow, planets, knowsCollected));
        return knowsCollected
            ? result
            : result with { Message = result.Message + " The file has no \"Genuses\" column, so sampled planets can't be excluded: import the search's link instead." };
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

    public void SetVisited(string body, bool visited) => Update(r => r.WithVisited(body, visited));

    public void SetVisited(IReadOnlyCollection<string> bodies, bool visited)
    {
        if (bodies.Count > 0)
            Update(r => r.WithVisited(bodies, visited));
    }

    /// <summary>The journal says we landed on <paramref name="body"/>. Called on the journal watcher's thread.</summary>
    internal void Land(string? body)
    {
        if (!string.IsNullOrEmpty(body))
            Update(r => r.WithVisited(body));
    }

    private void Update(Func<BioRoute, BioRoute> change)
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

    private BioImportResult Use(BioRoute route)
    {
        lock (_lock)
        {
            _current = route;
            _store.Save(route);
        }
        Changed?.Invoke(this, EventArgs.Empty);

        var message = $"Imported {Plural(route.Planets.Count, "planet")} in {Plural(route.SystemCount, "system")}.";
        if (route.KnowsCollected)
            message += $" {Count(route.NotCollectedCount)} not sampled yet.";
        return new BioImportResult(true, message);
    }

    internal static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"1 planet", "1,200 planets".</summary>
    internal static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Count(count)} {noun}s";
}
