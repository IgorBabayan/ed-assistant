namespace ED.Assistant.Plugins.ExobiologyRoute.Routes;

/// <summary>
/// A planet of a Spansh body search: its system, its full name, how many biological signals it
/// has, and whether Spansh already knows its genuses (someone has sampled it).
/// </summary>
public sealed record BioPlanet(string System, string Body, int BiologicalSignals, bool IsCollected);

/// <summary>
/// An imported Spansh body search, in Spansh's order (usually nearest first). Immutable: a new
/// import is a new route.
/// </summary>
/// <param name="KnowsCollected">
/// Whether the source says which planets were sampled: a search link always does, a CSV only when
/// it has a "Genuses" column. Without it no planet counts as collected.
/// </param>
public sealed class BioRoute(string name, string source, DateTime imported, IReadOnlyList<BioPlanet> planets, bool knowsCollected)
{
    public string Name { get; } = name;

    /// <summary>The search link or the CSV's path.</summary>
    public string Source { get; } = source;

    public DateTime Imported { get; } = imported;

    public IReadOnlyList<BioPlanet> Planets { get; } = planets;

    public bool KnowsCollected { get; } = knowsCollected;

    /// <summary>Planets someone has already sampled; counted once.</summary>
    public int CollectedCount { get; } = CountCollected(planets);

    public int NotCollectedCount => Planets.Count - CollectedCount;

    /// <summary>Planets in their own systems: "312 planets in 280 systems".</summary>
    public int SystemCount { get; } = planets.Select(p => p.System).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private static int CountCollected(IReadOnlyList<BioPlanet> planets)
    {
        var count = 0;
        for (var i = 0; i < planets.Count; i++)
            if (planets[i].IsCollected)
                count++;
        return count;
    }
}
