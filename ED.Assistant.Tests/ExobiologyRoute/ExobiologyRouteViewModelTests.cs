using System.Collections.Specialized;
using Avalonia;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>The Exobiology route page: its columns, the "Not visited"/"Visited" groups and the "Exclude collected" filter.</summary>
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

    private static string[] Bodies(IEnumerable<BioPlanetRow> rows) => rows.Select(r => r.Body).ToArray();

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
        }, vm.NotVisited.Select(r => (r.System, r.Body, r.Signals, r.IsCollected)));
        Assert.NotNull(vm.NotVisited[0].CollectedTip);
        Assert.Null(vm.NotVisited[1].CollectedTip);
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
        Assert.Equal(("2 planets", "2 planets"), (vm.NotVisitedSummary, vm.VisitedSummary));
        Assert.All(vm.Visited, r => Assert.True(r.IsVisited));
        Assert.Equal("Mark as not visited", vm.Visited[0].ToggleTip);
        Assert.Equal("Mark as visited", vm.NotVisited[0].ToggleTip);
    }

    [Fact]
    public void AnyPlanet_CanBeMarked_AndMovesWithOneChangePerGroup()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.ExcludeCollected = false;
        var rows = vm.NotVisited.ToArray();
        vm.ToggleVisitedCommand.Execute(rows[1]);

        var open = new List<NotifyCollectionChangedAction>();
        var done = new List<NotifyCollectionChangedAction>();
        vm.NotVisited.CollectionChanged += (_, e) => open.Add(e.Action);
        vm.Visited.CollectionChanged += (_, e) => done.Add(e.Action);

        // Not the first one: a body search is no route, any planet can be visited
        vm.ToggleVisitedCommand.Execute(rows[3]);

        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, open);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, done);
        Assert.Equal(new[] { rows[3], rows[1] }, vm.Visited);
        Assert.True(rows[3].IsVisited);

        // Back to its place in Spansh's order, as the same row object
        open.Clear();
        done.Clear();
        vm.ToggleVisitedCommand.Execute(rows[3]);

        Assert.Equal(new[] { NotifyCollectionChangedAction.Add }, open);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove }, done);
        Assert.Equal(new[] { rows[0], rows[2], rows[3] }, vm.NotVisited);
        Assert.Equal(new[] { rows[1] }, vm.Visited);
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

        vm.ExcludeCollected = false;
        vm.ExcludeCollected = true;

        Assert.Equal(shown, vm.NotVisited);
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
        Assert.Equal(4, vm.NotVisited.Count);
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
        Assert.Equal(2, vm.NotVisited.Count);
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
