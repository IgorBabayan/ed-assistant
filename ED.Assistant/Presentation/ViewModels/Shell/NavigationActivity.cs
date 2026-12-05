using ED.Assistant.Domain.Types;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>What waits on the pages, shown as badges in the sidebar.</summary>
/// <param name="SamplesInProgress">Species of the current system scanned once or twice, not yet analysed.</param>
/// <param name="ActiveMissions">Missions accepted and not yet completed, failed or abandoned.</param>
public readonly record struct NavigationActivity(int SamplesInProgress, int ActiveMissions)
{
    public static NavigationActivity None => default;

    /// <summary>
    /// Read on the journal watcher thread with every state change: no LINQ, and nothing allocated while the
    /// current system has no organic scans (a few per system at most otherwise).
    /// </summary>
    public static NavigationActivity From(JournalState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new NavigationActivity(CountSamplesInProgress(state.Organics), state.Missions.Count);
    }

    internal static int CountSamplesInProgress(IReadOnlyList<ScanOrganicEvent> organics)
    {
        if (organics.Count == 0)
            return 0;

        // Newest first: the latest scan of a species tells whether it is still in progress
        HashSet<(long, int, string)>? seen = null;
        var count = 0;
        for (var i = organics.Count - 1; i >= 0; i--)
        {
            var scan = organics[i];
            if (string.IsNullOrEmpty(scan.SpeciesId))
                continue;

            seen ??= new HashSet<(long, int, string)>(SpeciesComparer.Instance);
            if (!seen.Add((scan.SystemAddress, scan.BodyId, scan.SpeciesId)))
                continue;

            if (scan.ScanType == ScanType.Log || scan.ScanType == ScanType.Sample)
                count++;
        }

        return count;
    }

    // Same species on the same body, whatever the case of its id (like the journal state applier)
    private sealed class SpeciesComparer : IEqualityComparer<(long System, int Body, string Species)>
    {
        public static readonly SpeciesComparer Instance = new();

        public bool Equals((long System, int Body, string Species) x, (long System, int Body, string Species) y)
            => x.System == y.System && x.Body == y.Body
               && string.Equals(x.Species, y.Species, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((long System, int Body, string Species) obj)
            => HashCode.Combine(obj.System, obj.Body, StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Species));
    }
}
