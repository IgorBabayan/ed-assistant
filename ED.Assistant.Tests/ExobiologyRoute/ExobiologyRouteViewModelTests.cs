using System.Collections.Specialized;
using Avalonia;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>
/// The Exobiology route page: its columns, the "Not visited"/"Visited" groups, the systems with several planets
/// inside them and the "Exclude collected" filter.
/// </summary>
public sealed class ExobiologyRouteViewModelTests
{
    private static readonly BioPlanet[] Planets =
    [
        new("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", 2, IsCollected: true),
        new("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", 2, IsCollected: false),
        new("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 2", 0, IsCollected: false),
        new("Col 285 Sector II-F b26-5", "Col 285 Sector II-F b26-5 B 6", 4, IsCollected: true)
    ];

    private static BioRoute Route(bool knowsCollected = true, params string[] visited) =>
        new("Body search · 4 planets", "link", DateTime.UtcNow, Planets, knowsCollected, visited);

    private sealed class FakeService : IBioRouteService
    {
        public BioRoute? Current { get; set; }
        public event EventHandler? Changed;
        public string? Link { get; private set; }
        public string? File { get; private set; }
        public BioImportResult Result { get; set; } = new(true, "Imported 4 planets in 3 systems. 2 not sampled yet.");
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Set(BioRoute? route) { Current = route; Changed?.Invoke(this, EventArgs.Empty); }

        public Task<BioImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
        {
            Link = link;
            if (Result.IsSuccess) Set(Route());
            return Task.FromResult(Result);
        }

        public Task<BioImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default)
        {
            File = path;
            if (Result.IsSuccess) Set(Route(knowsCollected: false));
            return Task.FromResult(Result);
        }

        public void Clear() => Set(null);

        public void SetVisited(string body, bool visited) => Set(Current?.WithVisited(body, visited));

        /// <summary>How many times several planets were marked at once.</summary>
        public int Batches { get; private set; }

        public void SetVisited(IReadOnlyCollection<string> bodies, bool visited)
        {
            Batches++;
            Set(Current?.WithVisited(bodies, visited));
        }
    }

    private sealed class FakePicker(string? file) : IBioRouteFilePicker
    {
        public Task<string?> PickCsvAsync(Visual? owner) => Task.FromResult(file);
    }

    private readonly FakeService _service = new();

    private readonly MemorySettings<ExobiologyRouteViewState> _viewState = new(new ExobiologyRouteViewState());

    private ExobiologyRouteViewModel Create(string? file = null) =>
        new(_service, new FakePicker(file), _viewState) { OnUIThread = action => action() };

    [Fact]
    public async Task Groups_StayAsLeft_ForTheNextVisitAndRun()
    {
        using (var vm = Create())
        {
            vm.ToggleNotVisitedGroupCommand.Execute(null);
            vm.ToggleVisitedGroupCommand.Execute(null);
            await vm.SavingViewState;
        }

        Assert.Equal(new ExobiologyRouteViewState { IsNotVisitedExpanded = false, IsVisitedExpanded = true }, _viewState.Current);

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

    /// <summary>The planets of a group in their order, the planets of a system in place of its header.</summary>
    private static BioPlanetRow[] Flat(IEnumerable<object> items) =>
        items.SelectMany(item => item switch
        {
            BioSystemRow system => system.Planets.ToArray(),
            BioPlanetRow row => [row],
            _ => throw new InvalidOperationException($"Unexpected item {item}")
        }).ToArray();

    private static string[] Bodies(IEnumerable<object> items) => Flat(items).Select(r => r.Body).ToArray();

    [Fact]
    public void ExcludeCollected_IsOnByDefault_AndHidesSampledPlanets()
    {
        _service.Current = Route();
        using var vm = Create();

        Assert.True(vm.ExcludeCollected);
        Assert.True(vm.CanExcludeCollected);
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1", "Wregoe DD-T b58-6 A 2" }, Bodies(vm.NotVisited));
        Assert.Empty(vm.Visited);
        Assert.Equal("2 of 4 planets · 2 sampled hidden", vm.Summary);
    }

    [Fact]
    public void Rows_ShowSystem_Planet_AndBiologicalSignals()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.ExcludeCollected = false;

        Assert.Equal(new[]
        {
            ("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", "2", true),
            ("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", "2", false),
            ("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 2", "—", false),
            ("Col 285 Sector II-F b26-5", "Col 285 Sector II-F b26-5 B 6", "4", true)
        }, Flat(vm.NotVisited).Select(r => (r.System, r.Body, r.Signals, r.IsCollected)));
        Assert.NotNull(Flat(vm.NotVisited)[0].CollectedTip);
        Assert.Null(Flat(vm.NotVisited)[1].CollectedTip);
        Assert.Equal("4 planets in 3 systems", vm.Summary);
    }

    [Fact]
    public void NotVisited_StartsOpen_Visited_Collapsed_AndBothToggle()
    {
        using var vm = Create();
        Assert.True(vm.IsNotVisitedExpanded);
        Assert.False(vm.IsVisitedExpanded);

        vm.ToggleVisitedGroupCommand.Execute(null);
        vm.ToggleNotVisitedGroupCommand.Execute(null);
        Assert.Equal((false, true), (vm.IsNotVisitedExpanded, vm.IsVisitedExpanded));
    }

    [Fact]
    public void VisitedPlanets_AreGrouped_LastVisitedFirst()
    {
        _service.Current = Route(true, "Wregoe DD-T b58-6 A 1", "Wregoe DD-T b58-6 A 2");
        using var vm = Create();
        vm.ExcludeCollected = false;

        Assert.Equal(new[] { "Wregoe FY-S b58-4 C 1", "Col 285 Sector II-F b26-5 B 6" }, Bodies(vm.NotVisited));
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 2", "Wregoe DD-T b58-6 A 1" }, Bodies(vm.Visited));
        Assert.Equal(("2 systems", "1 system"), (vm.NotVisitedSummary, vm.VisitedSummary));
        Assert.All(Flat(vm.Visited), r => Assert.True(r.IsVisited));
        Assert.Equal("Mark as not visited", Flat(vm.Visited)[0].ToggleTip);
        Assert.Equal("Mark as visited", Flat(vm.NotVisited)[0].ToggleTip);
    }

    [Fact]
    public void AnyPlanet_CanBeMarked_AndMovesWithOneChangePerGroup()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.ExcludeCollected = false;
        var rows = Flat(vm.NotVisited);
        vm.ToggleVisitedCommand.Execute(rows[1]);

        var open = new List<NotifyCollectionChangedAction>();
        var done = new List<NotifyCollectionChangedAction>();
        vm.NotVisited.CollectionChanged += (_, e) => open.Add(e.Action);
        vm.Visited.CollectionChanged += (_, e) => done.Add(e.Action);

        // Not the first one: a body search is no route, any planet can be visited
        vm.ToggleVisitedCommand.Execute(rows[3]);

        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, open);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, done);
        Assert.Equal(new object[] { rows[3], rows[1] }, vm.Visited);
        Assert.True(rows[3].IsVisited);

        // Back to its place in Spansh's order, as the same row object
        open.Clear();
        done.Clear();
        vm.ToggleVisitedCommand.Execute(rows[3]);

        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, open);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, done);
        Assert.Equal(new object[] { rows[0], rows[2], rows[3] }, vm.NotVisited);
        Assert.Equal(new object[] { rows[1] }, vm.Visited);
        Assert.False(rows[3].IsVisited);
    }

    [Fact]
    public void ExcludeCollected_AppliesToBothGroups()
    {
        _service.Current = Route(true, "Wregoe FY-S b58-4 C 1", "Wregoe DD-T b58-6 A 1");
        using var vm = Create();

        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 2" }, Bodies(vm.NotVisited));
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1" }, Bodies(vm.Visited));
        Assert.Equal("2 of 4 planets · 2 sampled hidden", vm.Summary);

        vm.ExcludeCollected = false;
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1", "Wregoe FY-S b58-4 C 1" }, Bodies(vm.Visited));
        Assert.Equal(2, vm.NotVisitedCount);
    }

    [Fact]
    public void Filtering_ReusesTheRows()
    {
        _service.Current = Route();
        using var vm = Create();
        var shown = vm.NotVisited.ToArray();
        var planets = Flat(shown);

        vm.ExcludeCollected = false;
        vm.ExcludeCollected = true;

        Assert.Equal(shown, vm.NotVisited);
        Assert.Equal(planets, Flat(vm.NotVisited));
    }

    [Fact]
    public void EverythingSampled_SaysSo()
    {
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, [Planets[0], Planets[3]], knowsCollected: true);
        using var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.False(vm.HasPlanets);
        Assert.True(vm.IsFilteredEmpty);

        vm.ExcludeCollected = false;
        Assert.True(vm.HasPlanets);
        Assert.False(vm.IsFilteredEmpty);
        Assert.Equal(2, vm.NotVisited.Count);
    }

    [Fact]
    public void CsvWithoutGenuses_ShowsEveryPlanet_AndExplainsWhy()
    {
        _service.Current = Route(knowsCollected: false);
        using var vm = Create();

        Assert.True(vm.ExcludeCollected);
        Assert.False(vm.CanExcludeCollected);
        Assert.True(vm.HasNoCollectedInfo);
        Assert.Equal(4, Flat(vm.NotVisited).Length);
    }

    [Fact]
    public async Task ImportLink_ShowsTheNewRoute_AndClearsTheBox()
    {
        using var vm = Create();
        Assert.False(vm.HasRoute);
        Assert.False(vm.ImportLinkCommand.CanExecute(null));

        vm.LinkText = BioSamples.Link;
        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal(BioSamples.Link, _service.Link);
        Assert.Empty(vm.LinkText);
        Assert.Equal((false, "Imported 4 planets in 3 systems. 2 not sampled yet."), (vm.IsError, vm.Message));
        Assert.True(vm.HasRoute);
        Assert.Equal(2, Flat(vm.NotVisited).Length);
        Assert.Equal("Body search · 4 planets", vm.Title);
    }

    [Fact]
    public async Task FailedImport_KeepsTheLink_AndSaysWhy()
    {
        _service.Result = new BioImportResult(false, "Spansh can't be reached.");
        using var vm = Create();
        vm.LinkText = BioSamples.Link;

        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal(BioSamples.Link, vm.LinkText);
        Assert.Equal((true, "Spansh can't be reached."), (vm.IsError, vm.Message));
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public async Task ImportFile_UsesThePickedCsv_OrNothingWhenCancelled()
    {
        using var cancelled = Create(file: null);
        await cancelled.ImportFileCommand.ExecuteAsync(null);
        Assert.Null(_service.File);

        using var vm = Create(file: "/tmp/bio.csv");
        await vm.ImportFileCommand.ExecuteAsync(null);
        Assert.Equal("/tmp/bio.csv", _service.File);
        Assert.True(vm.HasNoCollectedInfo);
    }

    [Fact]
    public void SystemWithSeveralPlanets_IsOneClosedItem_ThatOpens()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.ExcludeCollected = false;

        Assert.Equal(3, vm.NotVisited.Count);
        Assert.IsType<BioPlanetRow>(vm.NotVisited[0]);
        var system = Assert.IsType<BioSystemRow>(vm.NotVisited[1]);
        Assert.IsType<BioPlanetRow>(vm.NotVisited[2]);

        Assert.Equal("Wregoe DD-T b58-6", system.System);
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1", "Wregoe DD-T b58-6 A 2" }, system.Planets.Select(r => r.Body));
        Assert.Equal(("2 planets", "2"), (system.PlanetsText, system.Signals));
        Assert.False(system.IsCollected);
        Assert.False(system.IsVisited);

        Assert.False(system.IsExpanded);
        Assert.Equal("Show the system's planets", system.ToggleTip);
        system.ToggleCommand.Execute(null);
        Assert.True(system.IsExpanded);
        Assert.Equal("Hide the system's planets", system.ToggleTip);
        system.ToggleCommand.Execute(null);
        Assert.False(system.IsExpanded);
    }

    [Theory]
    [InlineData("Schee Flyuae FM-C d13-3748", "Schee Flyuae FM-C d13-3748 B 2", "B 2")]
    [InlineData("Schee Flyuae FM-C d13-3748", "schee flyuae fm-c d13-3748 AB 1 a", "AB 1 a")]
    [InlineData("Sol", "Earth", "Earth")]
    [InlineData("Sol", "Sol", "Sol")]
    [InlineData("Col 285", "Col 2851 A 1", "Col 2851 A 1")]
    public void PlanetsUnderTheirSystem_ShowTheNameWithoutTheSystems(string system, string body, string expected)
        => Assert.Equal(expected, new BioPlanetRow(new BioPlanet(system, body, 1, false)).ShortBody);

    [Fact]
    public void OnlyTheLastPlanetOfASystem_EndsTheTree_AsPlanetsComeAndGo()
    {
        BioPlanet[] planets =
        [
            new("Schee Flyuae FM-C d13-3748", "Schee Flyuae FM-C d13-3748 B 2", 0, false),
            new("Schee Flyuae FM-C d13-3748", "Schee Flyuae FM-C d13-3748 C 3", 0, false),
            new("Schee Flyuae FM-C d13-3748", "Schee Flyuae FM-C d13-3748 C 4", 0, false)
        ];
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, planets, knowsCollected: true);
        using var vm = Create();

        var system = Assert.IsType<BioSystemRow>(Assert.Single(vm.NotVisited));
        var rows = system.Planets.ToArray();
        Assert.Equal(new[] { false, false, true }, rows.Select(r => r.IsLastInSystem));

        vm.ToggleVisitedCommand.Execute(rows[2]);
        Assert.Equal(new[] { false, true }, system.Planets.Select(r => r.IsLastInSystem));
        Assert.Equal(new[] { "B 2", "C 3" }, system.Planets.Select(r => r.ShortBody));
    }

    [Fact]
    public void GroupHeaders_CountSystems_NotPlanets()
    {
        // Two planets visited in two systems, two in one system and one alone still to visit
        _service.Current = Route(true, "Wregoe FY-S b58-4 C 1", "Col 285 Sector II-F b26-5 B 6");
        using var vm = Create();
        vm.ExcludeCollected = false;

        Assert.Equal(("2 systems", 2), (vm.VisitedSummary, vm.VisitedCount));
        Assert.Equal(("1 system", 2), (vm.NotVisitedSummary, vm.NotVisitedCount));

        vm.ToggleVisitedCommand.Execute(Flat(vm.NotVisited)[0]);
        Assert.Equal(("3 systems", "1 system"), (vm.VisitedSummary, vm.NotVisitedSummary));
    }

    [Fact]
    public void MarkingAPlanet_OfAnOpenSystem_TouchesOnlyThatSystem_AndKeepsItOpen()
    {
        BioPlanet[] planets =
        [
            new("Schee Flyuae ZK-E d12-7690", "Schee Flyuae ZK-E d12-7690 A 1", 1, false),
            new("Schee Flyuae ZK-E d12-7690", "Schee Flyuae ZK-E d12-7690 A 2", 2, false),
            new("Schee Flyuae ZK-E d12-7690", "Schee Flyuae ZK-E d12-7690 A 3", 0, false),
            new("Schee Flyuae BQ-P e5-2937", "Schee Flyuae BQ-P e5-2937 D 3", 3, false)
        ];
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, planets, knowsCollected: true);
        using var vm = Create();

        var system = Assert.IsType<BioSystemRow>(vm.NotVisited[0]);
        Assert.Equal(("3 planets", "3"), (system.PlanetsText, system.Signals));
        system.IsExpanded = true;
        var rows = system.Planets.ToArray();

        var outer = new List<NotifyCollectionChangedAction>();
        var inner = new List<NotifyCollectionChangedAction>();
        vm.NotVisited.CollectionChanged += (_, e) => outer.Add(e.Action);
        system.Planets.CollectionChanged += (_, e) => inner.Add(e.Action);

        vm.ToggleVisitedCommand.Execute(rows[1]);

        // The system stays, one planet leaves it; the planet goes alone into "Visited"
        Assert.Empty(outer);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, inner);
        Assert.Equal(new[] { rows[0], rows[2] }, system.Planets);
        Assert.Equal(("2 planets", "1"), (system.PlanetsText, system.Signals));
        Assert.Equal(new object[] { rows[1] }, vm.Visited);

        // Down to one planet the system is a plain row; back to two, the same system comes back, still open
        vm.ToggleVisitedCommand.Execute(rows[0]);
        Assert.Same(rows[2], vm.NotVisited[0]);
        var visited = Assert.IsType<BioSystemRow>(vm.Visited[0]);
        Assert.True(visited.IsVisited);
        Assert.Equal(new[] { rows[0], rows[1] }, visited.Planets);

        vm.ToggleVisitedCommand.Execute(rows[0]);
        Assert.Same(system, vm.NotVisited[0]);
        Assert.True(system.IsExpanded);
        Assert.Equal(new[] { rows[0], rows[2] }, system.Planets);
    }

    [Fact]
    public void MarkingASystem_MovesAllItsPlanets_WithOneChangePerGroup_AndBack()
    {
        BioPlanet[] planets =
        [
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 4", 0, false),
            new("Schee Flyuae BQ-P e5-2937", "Schee Flyuae BQ-P e5-2937 D 3", 3, false),
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 6", 2, false)
        ];
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, planets, knowsCollected: true);
        using var vm = Create();

        var system = Assert.IsType<BioSystemRow>(vm.NotVisited[0]);
        Assert.Equal("Mark all planets as visited", system.MarkTip);
        var rows = system.Planets.ToArray();
        var other = vm.NotVisited[1];

        var open = new List<NotifyCollectionChangedAction>();
        var done = new List<NotifyCollectionChangedAction>();
        vm.NotVisited.CollectionChanged += (_, e) => open.Add(e.Action);
        vm.Visited.CollectionChanged += (_, e) => done.Add(e.Action);

        vm.ToggleSystemVisitedCommand.Execute(system);

        // One change of the route for both planets; the system leaves one group and enters the other, its planets in the same order
        Assert.Equal(1, _service.Batches);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, open);
        Assert.Single(done);
        Assert.Equal(new[] { other }, vm.NotVisited);
        var visited = Assert.IsType<BioSystemRow>(Assert.Single(vm.Visited));
        Assert.True(visited.IsVisited);
        Assert.Equal("Mark all planets as not visited", visited.MarkTip);
        Assert.Equal(rows, visited.Planets);
        Assert.All(rows, row => Assert.True(row.IsVisited));
        Assert.Equal(new[] { "Agnaix KM-U d3-58 A 6", "Agnaix KM-U d3-58 A 4" }, _service.Current!.Visited);
        Assert.Equal((1, 2, 1, 1), (vm.NotVisitedCount, vm.VisitedCount, vm.NotVisitedSystemCount, vm.VisitedSystemCount));

        // The mark of the visited system brings them all back, where Spansh had them
        vm.ToggleSystemVisitedCommand.Execute(visited);

        Assert.Equal(2, _service.Batches);
        Assert.Empty(vm.Visited);
        Assert.Equal(new[] { system, other }, vm.NotVisited);
        Assert.Equal(rows, system.Planets);
        Assert.All(rows, row => Assert.False(row.IsVisited));
        Assert.Empty(_service.Current.Visited);
    }

    [Fact]
    public void MarkingASystem_MovesOnlyThePlanetsUnderIt_AndJoinsThoseAlreadyVisited()
    {
        BioPlanet[] planets =
        [
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 4", 1, false),
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 5", 1, false),
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 6", 1, false),
            new("Agnaix KM-U d3-58", "Agnaix KM-U d3-58 A 7", 1, true)
        ];
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, planets, knowsCollected: true, ["Agnaix KM-U d3-58 A 5"]);
        using var vm = Create();

        // A 5 is visited already, A 7 is sampled and hidden: the system lists A 4 and A 6
        var system = Assert.IsType<BioSystemRow>(Assert.Single(vm.NotVisited));
        Assert.Equal(new[] { "A 4", "A 6" }, system.Planets.Select(p => p.ShortBody));
        var alone = Assert.IsType<BioPlanetRow>(Assert.Single(vm.Visited));

        vm.ToggleSystemVisitedCommand.Execute(system);

        Assert.Empty(vm.NotVisited);
        var visited = Assert.IsType<BioSystemRow>(Assert.Single(vm.Visited));
        Assert.Equal(new[] { "A 4", "A 6", "A 5" }, visited.Planets.Select(p => p.ShortBody));
        Assert.Contains(alone, visited.Planets);
        // The hidden planet was not under the header: it stays as it was
        Assert.False(_service.Current!.IsVisited("Agnaix KM-U d3-58 A 7"));

        // Nothing to mark: the service is left alone
        vm.ToggleSystemVisitedCommand.Execute(null);
        vm.ToggleSystemVisitedCommand.Execute(new BioSystemRow("Empty", isVisited: false));
        Assert.Equal(1, _service.Batches);
    }

    [Fact]
    public void SystemOfSampledPlanets_IsMarkedCollected_AndFollowsTheFilter()
    {
        BioPlanet[] planets =
        [
            new("Wregoe AA-A a1-1", "Wregoe AA-A a1-1 1", 2, true),
            new("Wregoe AA-A a1-1", "Wregoe AA-A a1-1 2", 1, true),
            new("Wregoe AA-A a1-1", "Wregoe AA-A a1-1 3", 4, false)
        ];
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, planets, knowsCollected: true);
        using var vm = Create();

        // Filtered down to one planet: no system header
        Assert.IsType<BioPlanetRow>(Assert.Single(vm.NotVisited));

        vm.ExcludeCollected = false;
        var system = Assert.IsType<BioSystemRow>(Assert.Single(vm.NotVisited));
        Assert.Equal(("3 planets", "7", false), (system.PlanetsText, system.Signals, system.IsCollected));

        vm.ToggleVisitedCommand.Execute(system.Planets[2]);
        Assert.True(system.IsCollected);
        Assert.Equal("2 planets", system.PlanetsText);
    }

    [Fact]
    public void NewRoute_StartsWithItsSystemsClosed()
    {
        _service.Current = Route();
        using var vm = Create();
        var system = Assert.IsType<BioSystemRow>(Assert.Single(vm.NotVisited));
        system.IsExpanded = true;

        // A new import brings new planets, even of the same search
        _service.Set(new BioRoute("Body search · 4 planets", "link", DateTime.UtcNow, Planets.ToArray(), knowsCollected: true));

        var again = Assert.IsType<BioSystemRow>(Assert.Single(vm.NotVisited));
        Assert.NotSame(system, again);
        Assert.False(again.IsExpanded);
    }

    [Fact]
    public void Clear_EmptiesThePage_AndDispose_StopsListening()
    {
        _service.Current = Route(true, "Wregoe DD-T b58-6 A 1");
        var vm = Create();

        vm.ClearCommand.Execute(null);

        Assert.False(vm.HasRoute);
        Assert.Empty(vm.NotVisited);
        Assert.Empty(vm.Visited);
        Assert.Empty(vm.Summary);

        vm.Dispose();
        Assert.Equal(0, _service.Listeners);
    }
}
