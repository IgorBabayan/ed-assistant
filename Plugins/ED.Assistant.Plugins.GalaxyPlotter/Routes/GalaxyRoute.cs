namespace ED.Assistant.Plugins.GalaxyPlotter.Routes;

/// <summary>
/// One system of a Galaxy Plotter route, with the two marks Spansh shows for it: fill the tank
/// here (Spansh's "Refuel", a yellow row on its results page) and a neutron star to supercharge at.
/// </summary>
public sealed record GalaxyJump(string System, bool Refuel, bool Neutron);

/// <summary>
/// A route imported from Spansh's Galaxy Plotter (the exact plotter) and the systems already
/// visited. Visited systems are kept by name (case-insensitive), like the Expedition page.
/// Immutable: ticking a system makes a new route; the counts and lookups are built once per route
/// object, so the page and the journal never walk the jumps to answer them.
/// </summary>
public sealed class GalaxyRoute
{
    private readonly HashSet<string> _systems;
    private readonly HashSet<string> _visited;

    /// <param name="visited">System names, in the order they were visited; names not on the route are dropped.</param>
    public GalaxyRoute(string name, string source, DateTime imported, IReadOnlyList<GalaxyJump> jumps, IReadOnlyList<string>? visited = null)
    {
        Name = name;
        Source = source;
        Imported = imported;
        Jumps = jumps;

        _systems = new HashSet<string>(jumps.Count, StringComparer.OrdinalIgnoreCase);
        int refuels = 0, neutrons = 0;
        foreach (var jump in jumps)
        {
            _systems.Add(jump.System);
            if (jump.Refuel)
                refuels++;
            if (jump.Neutron)
                neutrons++;
        }
        RefuelCount = refuels;
        NeutronCount = neutrons;

        // Only systems of this route, each once, in the order they were visited
        _visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visited = (visited ?? []).Where(v => _systems.Contains(v) && _visited.Add(v)).ToArray();

        var next = -1;
        var visitedCount = 0;
        for (var i = 0; i < jumps.Count; i++)
        {
            if (_visited.Contains(jumps[i].System))
                visitedCount++;
            else if (next < 0)
                next = i;
        }
        NextIndex = next;
        VisitedCount = visitedCount;
    }

    public string Name { get; }

    /// <summary>The Spansh results link it came from.</summary>
    public string Source { get; }

    public DateTime Imported { get; }

    /// <summary>The route in Spansh's order: the start first, the destination last.</summary>
    public IReadOnlyList<GalaxyJump> Jumps { get; }

    /// <summary>Visited systems, the first visited first.</summary>
    public IReadOnlyList<string> Visited { get; }

    /// <summary>Systems of the route visited (a name on the route twice counts twice).</summary>
    public int VisitedCount { get; }

    /// <summary>Systems where Spansh says to refuel.</summary>
    public int RefuelCount { get; }

    /// <summary>Systems with a neutron star to supercharge at.</summary>
    public int NeutronCount { get; }

    /// <summary>The first system not visited yet, in route order; -1 when all are.</summary>
    public int NextIndex { get; }

    public GalaxyJump? Next => NextIndex >= 0 ? Jumps[NextIndex] : null;

    public bool IsComplete => Jumps.Count > 0 && NextIndex < 0;

    public bool IsVisited(string system) => _visited.Contains(system);

    /// <summary>Whether <paramref name="system"/> is on this route.</summary>
    public bool HasSystem(string system) => _systems.Contains(system);

    /// <summary>The same route with <paramref name="system"/> ticked (or unticked); itself when nothing changes.</summary>
    public GalaxyRoute WithVisited(string system, bool visited = true)
    {
        if (!HasSystem(system) || IsVisited(system) == visited)
            return this;

        var list = visited
            ? Visited.Append(Jumps.First(j => string.Equals(j.System, system, StringComparison.OrdinalIgnoreCase)).System)
            : Visited.Where(v => !string.Equals(v, system, StringComparison.OrdinalIgnoreCase));
        return new GalaxyRoute(Name, Source, Imported, Jumps, list.ToArray());
    }
}
