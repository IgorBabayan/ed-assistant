using System.Collections.Specialized;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;
using ED.Assistant.Plugins.GalaxyPlotter.Services;
using ED.Assistant.Plugins.GalaxyPlotter.ViewModels;
using Material.Icons;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.GalaxyPlotter;

/// <summary>The Galaxy plotter page: its two groups, the refuel and neutron marks, and the next system.</summary>
public sealed class GalaxyPlotterViewModelTests
{
    private static readonly GalaxyJump[] Jumps =
    [
        new("Sol", false, false),
        new("Alpha Centauri", true, true),
        new("Sirius", false, true),
        new("Vega", true, false)
    ];

    private static GalaxyRoute Route(params string[] visited) => new("Sol → Vega", "link", DateTime.UtcNow, Jumps, visited);

    private sealed class FakeService : IGalaxyPlotterService
    {
        public GalaxyRoute? Current { get; set; }
        public event EventHandler? Changed;
        public string? Link { get; private set; }
        public GalaxyImportResult Result { get; set; } = new(true, "Imported 4 systems: 2 refuel stops, 2 neutron stars.");
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Set(GalaxyRoute? route) { Current = route; Changed?.Invoke(this, EventArgs.Empty); }

        public Task<GalaxyImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
        {
            Link = link;
            if (Result.IsSuccess) Set(Route());
            return Task.FromResult(Result);
        }

        public void Clear() => Set(null);
        public void SetVisited(string system, bool visited) => Set(Current?.WithVisited(system, visited));
    }

    private readonly FakeService _service = new();

    private readonly MemorySettings<GalaxyPlotterViewState> _viewState = new(new GalaxyPlotterViewState());

    private GalaxyPlotterViewModel Create() => new(_service, _viewState) { OnUIThread = action => action() };

    [Fact]
    public async Task Groups_StayAsLeft_ForTheNextVisitAndRun()
    {
        using (var vm = Create())
        {
            vm.ToggleNotVisitedGroupCommand.Execute(null);
            vm.ToggleVisitedGroupCommand.Execute(null);
            await vm.SavingViewState;
        }

        Assert.Equal(new GalaxyPlotterViewState { IsNotVisitedExpanded = false, IsVisitedExpanded = true }, _viewState.Current);

        // The page built again (plugin reloaded, next run) opens the groups as they were left
        using var again = Create();
        Assert.False(again.IsNotVisitedExpanded);
        Assert.True(again.IsVisitedExpanded);
    }

    [Fact]
    public void RestoringTheGroups_SavesNothing()
    {
        var saves = 0;
        _viewState.Changed += (_, _) => saves++;

        using var vm = Create();

        Assert.True(vm.SavingViewState.IsCompleted);
        Assert.Equal(0, saves);
    }

    private static string[] Names(IEnumerable<GalaxyJumpRow> rows) => rows.Select(r => r.System).ToArray();

    [Fact]
    public void Rows_ShowRefuelAndNeutron_AsSpanshDoes()
    {
        _service.Current = Route();
        using var vm = Create();

        Assert.Equal(new[] { "No", "Yes", "No", "Yes" }, vm.NotVisited.Select(r => r.Refuel));
        Assert.Equal(new[] { "No", "Yes", "Yes", "No" }, vm.NotVisited.Select(r => r.Neutron));
        // Refuel stops are the yellow rows
        Assert.Equal(new[] { "Alpha Centauri", "Vega" }, Names(vm.NotVisited.Where(r => r.IsRefuel)));
        Assert.Equal(new[] { "Alpha Centauri", "Sirius" }, Names(vm.NotVisited.Where(r => r.IsNeutron)));
    }

    [Fact]
    public void Header_ProgressSummaryAndNextSystem()
    {
        _service.Current = Route("Sol");
        using var vm = Create();

        Assert.Equal(("Sol → Vega", "1 / 4 systems", "4 systems · 2 refuel stops · 2 neutron stars"), (vm.Title, vm.Progress, vm.Summary));
        Assert.Equal(("Alpha Centauri", "Refuel here · Neutron star", true, false), (vm.NextSystem, vm.NextDetail, vm.IsNextRefuel, vm.IsComplete));

        _service.Set(Route("Sol", "Alpha Centauri"));
        Assert.Equal(("Sirius", "Neutron star", false), (vm.NextSystem, vm.NextDetail, vm.IsNextRefuel));
        Assert.Equal("2 / 4 systems", vm.Progress);

        _service.Set(Route("Sol", "Alpha Centauri", "Sirius", "Vega"));
        Assert.Equal(("", "Route complete", true, false), (vm.NextSystem, vm.NextDetail, vm.IsComplete, vm.IsNextRefuel));

        _service.Set(null);
        Assert.Equal(("", "", "", "", false), (vm.Title, vm.Progress, vm.Summary, vm.NextDetail, vm.IsComplete));
    }

    [Fact]
    public void Texts()
    {
        Assert.Equal(("Yes", "No"), (GalaxyTexts.YesNo(true), GalaxyTexts.YesNo(false)));
        Assert.Equal(new[] { "Plain jump", "Refuel here · Neutron star", "Neutron star", "Refuel here" }, Jumps.Select(GalaxyTexts.Detail));
        Assert.Equal("NEXT SYSTEM", GalaxyTexts.NextHeading.Convert(false, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("ROUTE COMPLETE", GalaxyTexts.NextHeading.Convert(true, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(MaterialIconKind.CheckCircle, GalaxyTexts.TickIcon.Convert(true, typeof(MaterialIconKind), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(MaterialIconKind.CircleOutline, GalaxyTexts.TickIcon.Convert(false, typeof(MaterialIconKind), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Page_SplitsTheRoute_NextSystemFirst_LastVisitedFirst()
    {
        _service.Current = Route("Sirius", "Sol");
        using var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.Equal(new[] { "Alpha Centauri", "Vega" }, Names(vm.NotVisited));
        // The last visited comes first
        Assert.Equal(new[] { "Sol", "Sirius" }, Names(vm.Visited));
        Assert.Equal((2, 2, "2 systems", "2 systems"), (vm.NotVisitedCount, vm.VisitedCount, vm.NotVisitedSummary, vm.VisitedSummary));
        Assert.True(vm.NotVisited[0].IsNext);
        Assert.True(vm.Visited[0].IsLastVisited);
        Assert.True(vm.HasNotVisited && vm.HasVisited);
    }

    [Fact]
    public void NotVisited_StartsOpen_Visited_Collapsed_AndBothToggle()
    {
        using var vm = Create();
        Assert.True(vm.IsNotVisitedExpanded);
        Assert.False(vm.IsVisitedExpanded);

        vm.ToggleVisitedGroupCommand.Execute(null);
        Assert.True(vm.IsNotVisitedExpanded && vm.IsVisitedExpanded);

        vm.ToggleNotVisitedGroupCommand.Execute(null);
        Assert.False(vm.IsNotVisitedExpanded);
        Assert.True(vm.IsVisitedExpanded);
    }

    [Fact]
    public void OnlyTheHeadOfEachGroup_CanMove()
    {
        _service.Current = Route("Sol", "Alpha Centauri");
        using var vm = Create();

        Assert.Equal(new[] { true, false }, vm.NotVisited.Select(r => r.CanToggle));
        Assert.Equal(new[] { true, false }, vm.Visited.Select(r => r.CanToggle));
        Assert.Equal(new[] { "Mark as visited", "Only the next system can be marked as visited" }, vm.NotVisited.Select(r => r.ToggleTip));
        Assert.Equal(new[] { "Mark as not visited", "Only the last visited system can be marked as not visited" }, vm.Visited.Select(r => r.ToggleTip));

        // A row that isn't a head is left alone
        vm.ToggleVisitedCommand.Execute(vm.NotVisited[1]);
        vm.ToggleVisitedCommand.Execute(vm.Visited[1]);
        vm.ToggleVisitedCommand.Execute(null);
        Assert.Equal(new[] { "Sirius", "Vega" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));
    }

    [Fact]
    public void MarkingTheNextSystem_MovesItToTheHeadOfVisited_AndBack()
    {
        _service.Current = Route("Sol");
        using var vm = Create();
        var (notVisited, visited) = (vm.NotVisited, vm.Visited);
        var alpha = vm.NotVisited[0];

        vm.ToggleVisitedCommand.Execute(alpha);
        Assert.True(_service.Current!.IsVisited("Alpha Centauri"));
        Assert.Equal(new[] { "Sirius", "Vega" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));
        // The same row, now the last visited; the next system moved on
        Assert.Same(alpha, vm.Visited[0]);
        Assert.True(alpha is { IsVisited: true, IsLastVisited: true, IsNext: false, CanToggle: true, IsRefuel: true });
        Assert.False(vm.Visited[1].CanToggle);
        Assert.True(vm.NotVisited[0].IsNext);

        // Marking it as not visited puts it back at the head of "Not visited"
        vm.ToggleVisitedCommand.Execute(alpha);
        Assert.Equal(new[] { "Alpha Centauri", "Sirius", "Vega" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Sol" }, Names(vm.Visited));
        Assert.True(alpha is { IsVisited: false, IsNext: true, IsLastVisited: false });
        Assert.True(vm.Visited[0].IsLastVisited);

        // The bound lists are never replaced
        Assert.Same(notVisited, vm.NotVisited);
        Assert.Same(visited, vm.Visited);
    }

    [Fact]
    public void Ticking_MovesOneRow_TheRowsAndListsStay()
    {
        _service.Current = Route();
        using var vm = Create();
        var rows = vm.NotVisited.ToArray();
        var changes = new List<NotifyCollectionChangedAction>();
        vm.NotVisited.CollectionChanged += (_, e) => changes.Add(e.Action);
        vm.Visited.CollectionChanged += (_, e) => changes.Add(e.Action);

        // The journal ticks a system
        _service.Set(Route("Sol"));

        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Reset }, changes);
        Assert.Same(rows[0], vm.Visited[0]);
        Assert.Equal(new[] { rows[1], rows[2], rows[3] }, vm.NotVisited);

        changes.Clear();
        _service.Set(Route("Sol", "Alpha Centauri"));
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add }, changes);
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));

        // The same route object again changes nothing
        changes.Clear();
        vm.Show(_service.Current);
        Assert.Empty(changes);

        // A new route builds new rows
        vm.Show(new GalaxyRoute("Other", "x", DateTime.UtcNow, [new GalaxyJump("Achenar", true, false)]));
        Assert.Equal("Achenar", Assert.Single(vm.NotVisited).System);
        Assert.Empty(vm.Visited);

        vm.Show(null);
        Assert.Empty(vm.NotVisited);
        Assert.Empty(vm.Visited);
        Assert.Equal((0, 0, false, false), (vm.NotVisitedCount, vm.VisitedCount, vm.HasNotVisited, vm.HasVisited));
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public async Task ImportLink_ClearsTheBox_AndSaysWhatHappened()
    {
        using var vm = Create();
        Assert.False(vm.ImportLinkCommand.CanExecute(null));

        vm.LinkText = "https://spansh.co.uk/exact-plotter/results/abc";
        Assert.True(vm.ImportLinkCommand.CanExecute(null));
        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal("https://spansh.co.uk/exact-plotter/results/abc", _service.Link);
        Assert.Equal(string.Empty, vm.LinkText);
        Assert.Equal(("Imported 4 systems: 2 refuel stops, 2 neutron stars.", false, true), (vm.Message, vm.IsError, vm.HasMessage));
        Assert.False(vm.IsBusy);
        Assert.True(vm.HasRoute);

        _service.Result = new GalaxyImportResult(false, "Spansh can't be reached.");
        vm.LinkText = "abcdefgh";
        await vm.ImportLinkCommand.ExecuteAsync(null);
        Assert.Equal(("abcdefgh", "Spansh can't be reached.", true), (vm.LinkText, vm.Message, vm.IsError));
    }

    [Fact]
    public void ToggleAndClear_GoThroughTheService()
    {
        _service.Current = Route();
        using var vm = Create();

        vm.ToggleVisitedCommand.Execute(vm.NotVisited[0]);
        Assert.True(_service.Current!.IsVisited("Sol"));
        Assert.True(vm.Visited[0].IsVisited);

        vm.ClearCommand.Execute(null);
        Assert.Null(_service.Current);
        Assert.Empty(vm.NotVisited);
        Assert.Empty(vm.Visited);
        Assert.False(vm.HasMessage);
    }

    [Fact]
    public async Task JournalSnapshots_AreIgnored_AndDisposeStopsListening()
    {
        var vm = Create();
        await vm.OnJournalChangedAsync(new PluginJournalSnapshot("Cmdr", "Ship", "Journal.log", "FSDJump"), CancellationToken.None);
        Assert.Equal(1, _service.Listeners);

        vm.Dispose();
        Assert.Equal(0, _service.Listeners);
    }
}
