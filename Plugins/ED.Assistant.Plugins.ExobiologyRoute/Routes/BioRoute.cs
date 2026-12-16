namespace ED.Assistant.Plugins.ExobiologyRoute.Routes;

/// <summary>
/// A planet of a Spansh body search: its system, its full name, how many biological signals it
/// has, and whether Spansh already knows its genuses (someone has sampled it).
/// </summary>
public sealed record BioPlanet(string System, string Body, int BiologicalSignals, bool IsCollected);

/// <summary>
/// An imported Spansh body search, in Spansh's order (usually nearest first), and the planets
/// already visited. Visited planets are kept by body name (case-insensitive): CSV exports carry
/// names, not body ids. Immutable: marking a planet makes a new route, which builds its lookups once.
/// </summary>
public sealed class BioRoute
{
    private readonly HashSet<string> _bodies;
    private readonly HashSet<string> _visited;

    /// <param name="knowsCollected">
    /// Whether the source says which planets were sampled: a search link always does, a CSV only when
    /// it has a "Genuses" column. Without it no planet counts as collected.
    /// </param>
    /// <param name="visited">Body names, in the order they were visited; names not on the route are dropped.</param>
    public BioRoute(string name, string source, DateTime imported, IReadOnlyList<BioPlanet> planets, bool knowsCollected,
        IReadOnlyList<string>? visited = null)
    {
        Name = name;
        Source = source;
        Imported = imported;
        Planets = planets;
        KnowsCollected = knowsCollected;

        _bodies = new HashSet<string>(planets.Count, StringComparer.OrdinalIgnoreCase);
        var systems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var collected = 0;
        foreach (var planet in planets)
        {
            _bodies.Add(planet.Body);
            systems.Add(planet.System);
            if (planet.IsCollected)
                collected++;
        }
        CollectedCount = collected;
        SystemCount = systems.Count;

        // Only bodies of this route, each once, in the order they were visited
        _visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visited = (visited ?? []).Where(v => _bodies.Contains(v) && _visited.Add(v)).ToArray();
    }

    public string Name { get; }

    /// <summary>The search link or the CSV's path.</summary>
    public string Source { get; }

    public DateTime Imported { get; }

    public IReadOnlyList<BioPlanet> Planets { get; }

    public bool KnowsCollected { get; }

    /// <summary>Planets someone has already sampled.</summary>
    public int CollectedCount { get; }

    public int NotCollectedCount => Planets.Count - CollectedCount;

    /// <summary>Planets in their own systems: "312 planets in 280 systems".</summary>
    public int SystemCount { get; }

    /// <summary>Visited bodies, the first visited first.</summary>
    public IReadOnlyList<string> Visited { get; }

    public bool IsVisited(string body) => _visited.Contains(body);

    /// <summary>Whether <paramref name="body"/> is a planet of this route.</summary>
    public bool HasBody(string body) => _bodies.Contains(body);

    /// <summary>The same route with <paramref name="body"/> marked visited (or not); itself when nothing changes.</summary>
    public BioRoute WithVisited(string body, bool visited = true)
    {
        if (!HasBody(body) || IsVisited(body) == visited)
            return this;

        var list = visited
            ? Visited.Append(Planets.First(p => string.Equals(p.Body, body, StringComparison.OrdinalIgnoreCase)).Body)
            : Visited.Where(v => !string.Equals(v, body, StringComparison.OrdinalIgnoreCase));
        return new BioRoute(Name, Source, Imported, Planets, KnowsCollected, list.ToArray());
    }

    /// <summary>
    /// The same route with every one of <paramref name="bodies"/> marked visited (in their order) or not: one new
    /// route however many they are; itself when nothing changes. Bodies not on the route are skipped.
    /// </summary>
    public BioRoute WithVisited(IReadOnlyCollection<string> bodies, bool visited)
    {
        List<string>? list = null;
        if (visited)
        {
            foreach (var body in bodies)
            {
                // The route's own spelling of the name; a body given twice is kept once by the new route
                if (_bodies.TryGetValue(body, out var name) && !_visited.Contains(name))
                    (list ??= new List<string>(Visited.Count + bodies.Count)).Add(name);
            }

            if (list is null)
                return this;
            list.InsertRange(0, Visited);
        }
        else
        {
            HashSet<string>? gone = null;
            foreach (var body in bodies)
            {
                if (_visited.Contains(body))
                    (gone ??= new HashSet<string>(bodies.Count, StringComparer.OrdinalIgnoreCase)).Add(body);
            }

            if (gone is null)
                return this;
            list = new List<string>(Visited.Count - gone.Count);
            foreach (var body in Visited)
            {
                if (!gone.Contains(body))
                    list.Add(body);
            }
        }

        return new BioRoute(Name, Source, Imported, Planets, KnowsCollected, list);
    }
}
