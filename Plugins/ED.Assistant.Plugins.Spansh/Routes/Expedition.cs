namespace ED.Assistant.Plugins.Spansh.Routes;

public enum ExpeditionKind
{
    /// <summary>A plain list of systems (a neutron route, or any CSV with a "System Name" column).</summary>
    Route,
    RoadToRiches,
    Exobiology
}

/// <summary>A body worth visiting on a stop.</summary>
/// <param name="Value">Credits Spansh estimates (mapping value for Road to Riches, species value for Exomastery).</param>
/// <param name="Species">Exomastery: the most valuable species Spansh expects there.</param>
public sealed record ExpeditionBody(string Name, string Subtype, long Value, string Species = "");

/// <param name="Jumps">Jumps from the previous stop, as Spansh plotted them.</param>
public sealed record ExpeditionStop(string System, int Jumps, IReadOnlyList<ExpeditionBody> Bodies)
{
    public long Value => Bodies.Sum(b => b.Value);
}

/// <summary>
/// A route imported from Spansh, and the stops already visited. Visited systems are kept by name
/// (case-insensitive): Spansh exports carry names, not system addresses. Immutable: ticking a stop
/// makes a new expedition, which builds its name lookups once.
/// </summary>
public sealed class Expedition
{
    private readonly HashSet<string> _visited;
    private readonly HashSet<string> _stops;

    public Expedition(string name, ExpeditionKind kind, string source, DateTime imported,
        IReadOnlyList<ExpeditionStop> stops, IReadOnlyList<string>? visited = null)
    {
        Name = name;
        Kind = kind;
        Source = source;
        Imported = imported;
        Stops = stops;
        _stops = new HashSet<string>(stops.Select(s => s.System), StringComparer.OrdinalIgnoreCase);
        // Only names of this route's stops, each once, in the order they were ticked
        _visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visited = (visited ?? []).Where(v => _stops.Contains(v) && _visited.Add(v)).ToArray();
    }

    public string Name { get; }
    public ExpeditionKind Kind { get; }

    /// <summary>The Spansh link or the file it came from.</summary>
    public string Source { get; }

    public DateTime Imported { get; }
    public IReadOnlyList<ExpeditionStop> Stops { get; }
    public IReadOnlyList<string> Visited { get; }

    public bool IsVisited(string system) => _visited.Contains(system);

    public int VisitedCount => Stops.Count(s => _visited.Contains(s.System));

    public bool IsComplete => Stops.Count > 0 && VisitedCount == Stops.Count;

    /// <summary>The first stop not visited yet, in route order; -1 when all are.</summary>
    public int NextIndex
    {
        get
        {
            for (var i = 0; i < Stops.Count; i++)
                if (!_visited.Contains(Stops[i].System))
                    return i;
            return -1;
        }
    }

    public ExpeditionStop? Next => NextIndex is >= 0 and var i ? Stops[i] : null;

    public long Value => Stops.Sum(s => s.Value);

    public long VisitedValue => Stops.Where(s => _visited.Contains(s.System)).Sum(s => s.Value);

    /// <summary>Whether <paramref name="system"/> is a stop of this route.</summary>
    public bool HasStop(string system) => _stops.Contains(system);

    /// <summary>The same route with <paramref name="system"/> ticked (or unticked); itself when nothing changes.</summary>
    public Expedition WithVisited(string system, bool visited = true)
    {
        if (!HasStop(system) || IsVisited(system) == visited)
            return this;

        var list = visited
            ? Visited.Append(Stops.First(s => string.Equals(s.System, system, StringComparison.OrdinalIgnoreCase)).System)
            : Visited.Where(v => !string.Equals(v, system, StringComparison.OrdinalIgnoreCase));
        return new Expedition(Name, Kind, Source, Imported, Stops, list.ToArray());
    }

    /// <summary>"Road to Riches", "Expressway to Exomastery", "Route".</summary>
    public static string KindName(ExpeditionKind kind) => kind switch
    {
        ExpeditionKind.RoadToRiches => "Road to Riches",
        ExpeditionKind.Exobiology => "Expressway to Exomastery",
        _ => "Route"
    };
}
