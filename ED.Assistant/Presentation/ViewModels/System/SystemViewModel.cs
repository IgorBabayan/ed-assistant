using System.ComponentModel;
using System.Globalization;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.System;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Collections;

namespace ED.Assistant.Presentation.ViewModels.System;

public partial class SystemViewModel : LoadableViewModel
{
    private readonly ISystemStructureBuilder _structureBuilder;
    private readonly IExpansionStateStore _expansion;

    // The tree is rebuilt on every change: the bodies closed by the commander are kept here, and in the
    // expansion store (one system at a time) so they outlive the page and the run
    private readonly HashSet<int> _collapsedBodies = [];
    private long? _expansionSystem;
    private bool _expansionRestored;

    private long? _lastAddress;
    private ScanEvent[] _lastScans = [];
    private FSSBodySignalsEvent[] _lastSignals = [];

    // Structure of the current system; the tree is rebuilt from it when a filter changes
    private IReadOnlyList<SystemBodyNode> _roots = [];

    [ObservableProperty]
    public partial SystemBodyNodeViewModel? SelectedBody { get; set; }

    /// <summary>Search box of the system structure: body name contains the text.</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>Filter button: only bodies with signals (and the bodies they orbit).</summary>
    [ObservableProperty]
    public partial bool OnlyWithSignals { get; set; }

    /// <summary>Sort button: siblings by distance from the arrival star instead of the journal's order.</summary>
    [ObservableProperty]
    public partial bool SortByDistance { get; set; }

    [ObservableProperty]
    public partial bool HasNoBodies { get; private set; } = true;

    /// <summary>"Worth 1.2 M scanned · 6.8 M mapped": every scanned body, whatever the filters.</summary>
    [ObservableProperty]
    public partial string SystemValue { get; private set; } = string.Empty;

    public BulkObservableCollection<SystemBodyNodeViewModel> Bodies { get; } = [];

    public SystemViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
        ISystemStructureBuilder structureBuilder, IMemoryCache memoryCache, IExpansionStateStore expansion)
        : base(journalLoader, stateStore, memoryCache)
    {
        _structureBuilder = structureBuilder;
        _expansion = expansion;
    }

    protected override void UpdateFromState(JournalState state)
    {
        var address = state.CurrentSystemAddress;
        var scans = state.Scans.Values.ToArray();
        var signals = state.FSSSignals.Values.ToArray();
        // Replacements can change scan/signal details without changing dictionary counts.
        if (address == _lastAddress && scans.SequenceEqual(_lastScans) && signals.SequenceEqual(_lastSignals))
            return;

        // Build on the calling thread while the state is consistent, apply on the UI thread
        var structure = _structureBuilder.Build(state);
        var roots = structure.Roots.ToArray();

        var sameSystem = address == _lastAddress;
        _lastAddress = address;
        _lastScans = scans;
        _lastSignals = signals;

        RunOnUIThread(() => ApplyStructure(roots, sameSystem, address));
    }

    /// <summary>
    /// Shows a new structure of <paramref name="system"/>, keeping the selected body when it is the same system.
    /// UI thread only.
    /// </summary>
    internal void ApplyStructure(IReadOnlyList<SystemBodyNode> roots, bool keepSelection, long? system = null)
    {
        if (!_expansionRestored || system != _expansionSystem)
            RestoreExpansion(system);

        _roots = roots;
        SystemValue = ValueOf(roots);
        RebuildTree(keepSelection ? SelectedBody?.BodyId : null);
    }

    partial void OnSearchTextChanged(string value) => RebuildTree(SelectedBody?.BodyId);

    partial void OnOnlyWithSignalsChanged(bool value) => RebuildTree(SelectedBody?.BodyId);

    partial void OnSortByDistanceChanged(bool value) => RebuildTree(SelectedBody?.BodyId);

    /// <summary>The system's scanned bodies as sold now and once every planet is mapped; empty without values.</summary>
    internal static string ValueOf(IEnumerable<SystemBodyNode> roots)
    {
        long scanned = 0, mapped = 0;
        var stack = new Stack<SystemBodyNode>(roots);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            foreach (var child in node.Children)
                stack.Push(child);

            if (BodyValues.Estimate(node.Scan) is not { } estimate)
                continue;
            scanned += estimate.ScanValue;
            mapped += estimate.BestValue;
        }

        if (scanned == 0)
            return string.Empty;
        return mapped > scanned
            ? $"Worth {Compact(scanned)} scanned · {Compact(mapped)} mapped"
            : $"Worth {Compact(scanned)}";
    }

    /// <summary>"4.43 M"; small amounts in credits, where millions would read "0 M".</summary>
    private static string Compact(long credits) => credits >= 100_000
        ? ((decimal)credits).ToCompact()
        : $"{credits.ToString("#,0", global::System.Globalization.CultureInfo.InvariantCulture)} cr";

    private void RebuildTree(int? selectedId)
    {
        // A few dozen bodies at most: rebuilding the view models is cheaper than diffing them
        var bodies = SystemBodyNodeViewModel.BuildTree(_roots, SearchText, OnlyWithSignals, SortByDistance);
        foreach (var body in Walk(bodies))
            body.IsExpanded = !_collapsedBodies.Contains(body.BodyId);

        foreach (var old in Walk(Bodies))
            old.PropertyChanged -= OnBodyChanged;

        Bodies.ReplaceAll(bodies);

        foreach (var body in Walk(bodies))
            body.PropertyChanged += OnBodyChanged;

        SelectedBody = SystemBodyNodeViewModel.Find(bodies, selectedId) ?? bodies.FirstOrDefault();
        HasNoBodies = bodies.Count == 0;
    }

    private void OnBodyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not SystemBodyNodeViewModel body || e.PropertyName != nameof(SystemBodyNodeViewModel.IsExpanded))
            return;

        var changed = body.IsExpanded ? _collapsedBodies.Remove(body.BodyId) : _collapsedBodies.Add(body.BodyId);
        if (changed && _expansionSystem is { } system)
            _expansion.SetExpanded(ExpansionKey(system, body.BodyId), body.IsExpanded, defaultValue: true);
    }

    private const string ExpansionPrefix = "system/";

    private static string SystemPrefix(long system) => $"{ExpansionPrefix}{system.ToString(CultureInfo.InvariantCulture)}/body/";

    /// <summary>"system/&lt;system&gt;/body/3": the expand / collapse arrow of one body, kept in the expansion store.</summary>
    internal static string ExpansionKey(long system, int bodyId) =>
        SystemPrefix(system) + bodyId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Loads the bodies closed in <paramref name="system"/> and forgets the other systems'. UI thread only.</summary>
    private void RestoreExpansion(long? system)
    {
        _collapsedBodies.Clear();
        _expansionSystem = system;
        _expansionRestored = true;

        if (system is not { } address)
            return;

        var prefix = SystemPrefix(address);
        _expansion.Forget(ExpansionPrefix, keepPrefix: prefix);

        foreach (var (key, isExpanded) in _expansion.GetAll(prefix))
        {
            if (!isExpanded && int.TryParse(key.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bodyId))
                _collapsedBodies.Add(bodyId);
        }
    }

    private static IEnumerable<SystemBodyNodeViewModel> Walk(IEnumerable<SystemBodyNodeViewModel> nodes)
    {
        var stack = new Stack<SystemBodyNodeViewModel>(nodes);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            foreach (var child in node.Children)
                stack.Push(child);
        }
    }
}
