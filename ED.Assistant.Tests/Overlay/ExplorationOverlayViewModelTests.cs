using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.State;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Status;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Tests.Plugins;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The exobiology &amp; explorer popup: title, planets, focus from Status.json, the Explorer plugin, pin.</summary>
public sealed class ExplorationOverlayViewModelTests
{
    private const string Bio = "$SAA_SignalType_Biological;";
    private const long Address = 1;

    private sealed class MemoryStore : IExplorationOverlayStateStore
    {
        public OverlayState State { get; private set; } = new();
        public OverlayState Load() => State;
        public void Save(OverlayState state) => State = state;
    }

    private sealed class FakeStatus : IStatusWatchService
    {
        public GameStatus? Current { get; set; }
        public event EventHandler<GameStatus>? StatusChanged;
        public int Listeners => StatusChanged?.GetInvocationList().Length ?? 0;
        public void Publish(GameStatus status) { Current = status; StatusChanged?.Invoke(this, status); }
        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class FakeCatalog : IGenusCatalog
    {
        public int Reads { get; private set; }
        public Task<IReadOnlyList<Data.Biology.Genus>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<Data.Biology.Genus>>([]);
        }
        public Task<IReadOnlyDictionary<string, Data.Biology.Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, Data.Biology.Genus>>(new Dictionary<string, Data.Biology.Genus>());
    }

    private readonly JournalStateStore _state = new();
    private readonly MemoryStore _store = new();
    private readonly FakeStatus _status = new();
    private int _posts;

    private ExplorationOverlayViewModel Create(IPluginRuntime? runtime = null) =>
        new(_state, _store, runtime, _status) { OnUIThread = action => { _posts++; action(); } };

    private static JournalState InSystem(string name, params (int Body, int Bio)[] bodies)
    {
        var state = new JournalState { FSDJump = new FSDJumpEvent { StarSystem = name, SystemAddress = Address } };
        foreach (var (body, bio) in bodies)
            state.FSSSignals[body] = new FSSBodySignalsEvent
            {
                BodyId = body, SystemAddress = Address, BodyName = $"{name} {body}",
                Signals = [new SignalItem { TypeId = Bio, Count = bio }]
            };
        return state;
    }

    [Fact]
    public void Activate_ShowsTheSystemAndItsBiology_AndFollowsTheJournal()
    {
        _state.Update(InSystem("Sol", (1, 2), (2, 3)));
        using var vm = Create();
        Assert.False(vm.Exploration.HasRows);   // nothing built before it opens

        vm.Activate();

        Assert.Equal("Sol", vm.CurrentSystem.SystemName);
        Assert.Equal("5", vm.CurrentSystem.BioSignalText);
        Assert.False(vm.CurrentSystem.HasPlanets);
        Assert.Equal(2, vm.Exploration.Rows.Count);

        _state.Update(InSystem("Achenar"));
        Assert.Equal("Achenar", vm.CurrentSystem.SystemName);
        Assert.False(vm.Exploration.HasRows);
        Assert.Contains("Explorer plugin", vm.EmptyText);
    }

    [Fact]
    public void UnchangedContent_IsNotPostedAgain()
    {
        _state.Update(InSystem("Sol", (1, 2)));
        using var vm = Create();
        vm.Activate();
        var posts = _posts;

        _state.Update(InSystem("Sol", (1, 2)));

        Assert.Equal(posts, _posts);
    }

    [Fact]
    public void Status_TheBodyAtHandIsHighlighted_AndOnlyANewFocusRebuildsTheList()
    {
        _state.Update(InSystem("Sol", (1, 2)));
        using var vm = Create();
        vm.Activate();
        Assert.Equal(1, _status.Listeners);

        _status.Publish(new GameStatus(default, 0, 0, 1, 2, 3, "Sol 1"));
        Assert.True(Assert.Single(vm.Exploration.Rows).IsCurrent);
        var posts = _posts;

        // Flying around the same body: Status.json changes, the list doesn't
        for (var i = 0; i < 10; i++)
            _status.Publish(new GameStatus(default, (uint)i, 0, i, i, 3, "Sol 1", FuelMain: i));
        Assert.Equal(posts, _posts);

        vm.Deactivate();
        Assert.Equal(0, _status.Listeners);
        _state.Update(InSystem("Achenar"));
        Assert.Equal("Sol", vm.CurrentSystem.SystemName);   // closed: not followed
    }

    [Fact]
    public void WithoutTheExplorerPlugin_CompactAndNoMapping()
    {
        _state.Update(InSystem("Sol", (1, 2)));
        using var vm = Create();
        vm.Activate();
        _status.Publish(new GameStatus(default, 0, 0, null, null, null, "Sol 1", GuiFocus: GameStatus.SurfaceScannerFocus));

        Assert.False(vm.IsExplorerActive);
        Assert.Equal(ExplorationOverlayViewModel.CompactWidth, vm.WindowWidth);
        Assert.Equal(OverlayMapping.Hidden, Assert.Single(vm.Exploration.Rows).Mapping);
    }

    [Fact]
    public async Task ExplorerPlugin_ShowsMappingPlanetsAndTheValuablePlanets_WhileItRuns()
    {
        var folder = Directory.CreateTempSubdirectory("ed-assistant-exploration-");
        try
        {
            var root = Path.Combine(folder.FullName, "plugins");
            PluginTestFiles.CreateInstalledPlugin(root, key: ExplorationOverlayViewModel.ExplorerPluginKey);
            using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(root), _ => [new TestPlugin("explorer")]);

            var state = InSystem("Sol", (1, 2));
            state.Scans[1] = new ScanEvent { BodyId = 1, BodyName = "Sol 1", SystemAddress = Address, PlanetClass = "Rocky body" };
            state.Scans[2] = new ScanEvent { BodyId = 2, BodyName = "Sol 2", SystemAddress = Address, PlanetClass = "Water world" };
            state.Scans[3] = new ScanEvent { BodyId = 3, BodyName = "Sol 3", SystemAddress = Address, PlanetClass = "Icy body" };
            _state.Update(state);

            using var vm = Create(runtime);
            vm.Activate();
            Assert.Single(vm.Exploration.Rows);   // biology only

            await runtime.LoadAsync(ExplorationOverlayViewModel.ExplorerPluginKey);
            Assert.True(vm.IsExplorerActive);
            Assert.Equal(ExplorationOverlayViewModel.ExplorerWidth, vm.WindowWidth);
            Assert.Equal("3", vm.CurrentSystem.PlanetText);
            // The icy body has no biology and isn't valuable: no row
            Assert.Equal(new[] { 1, 2 }, vm.Exploration.Rows.Select(r => r.BodyId).Order());
            Assert.Equal(OverlayMapping.NotMapped, vm.Exploration.Rows.Single(r => r.BodyId == 2).Mapping);
            Assert.Equal(OverlayMapping.NotMapped, vm.Exploration.Rows.Single(r => r.BodyId == 1).Mapping);

            // The surface scanner open on body 1: it is being mapped
            _status.Publish(new GameStatus(default, 0, 0, null, null, null, null, GuiFocus: GameStatus.SurfaceScannerFocus,
                DestinationName: "Sol 1"));
            Assert.Equal(OverlayMapping.Mapping, vm.Exploration.Rows.Single(r => r.BodyId == 1).Mapping);

            // Body 2 only had to be mapped: once it is, it leaves
            var mapped = state.CreateSnapshot();
            mapped.MappedBodies.Add(2);
            _state.Update(mapped);
            Assert.Equal(1, Assert.Single(vm.Exploration.Rows).BodyId);

            // Nothing left at all: the popup says so, not that no planet was scanned
            var changed = new List<string?>();
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            var done = mapped.CreateSnapshot();
            done.Organics.Add(new ScanOrganicEvent { BodyId = 1, SystemAddress = Address, SpeciesId = "$A;", ScanType = (string)ScanType.Analyse });
            done.Organics.Add(new ScanOrganicEvent { BodyId = 1, SystemAddress = Address, SpeciesId = "$B;", ScanType = (string)ScanType.Analyse });
            _state.Update(done);
            Assert.False(vm.Exploration.HasRows);
            Assert.Contains("Nothing left", vm.EmptyText);
            Assert.Contains(nameof(vm.EmptyText), changed);
            _state.Update(mapped);

            await runtime.UnloadAsync(ExplorationOverlayViewModel.ExplorerPluginKey);
            Assert.False(vm.IsExplorerActive);
            Assert.False(vm.CurrentSystem.HasPlanets);
            Assert.Single(vm.Exploration.Rows);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Species_StillToCollectAreNamed_OnceTheCatalogueIsRead()
    {
        var state = InSystem("Tir", (5, 1));
        state.Organics.Add(new ScanOrganicEvent
        {
            BodyId = 5, SystemAddress = Address, SpeciesId = "$Codex_Ent_Bacterial_12_Name;", Species = "Bacterium Cerbrus",
            GenusId = "$Codex_Ent_Bacterial_Genus_Name;", Genus = "Bacterium", ScanType = (string)ScanType.Sample
        });
        _state.Update(state);
        var catalog = new FakeCatalog();
        using var vm = new ExplorationOverlayViewModel(_state, _store, status: _status, genusCatalog: catalog)
            { OnUIThread = action => action() };

        vm.Activate();
        await vm.LoadCatalogAsync(catalog);

        var line = Assert.Single(Assert.Single(vm.Exploration.Rows).Species.Items);
        Assert.Equal(("Bacterium Cerbrus", "1/3"), (line.Name, line.Status));

        // Read once, kept when the popup opens again
        vm.Deactivate();
        vm.Activate();
        Assert.Equal(2, catalog.Reads);   // the explicit load above, then the first Activate's
        vm.Deactivate();
        vm.Activate();
        Assert.Equal(2, catalog.Reads);
    }

    /// <summary>
    /// At startup the popup comes back while the journals are still read: they finish on their own thread (the
    /// list is posted, the catalogue not read yet) while the UI thread reads the catalogue (the list with the
    /// species shows at once). The older post then ran last and the species were gone until the biology changed.
    /// </summary>
    [Fact]
    public async Task Species_StayNamed_WhenAnOlderPostRunsAfterANewerList()
    {
        var state = InSystem("Tir", (5, 1));
        state.Organics.Add(new ScanOrganicEvent
        {
            BodyId = 5, SystemAddress = Address, SpeciesId = "$Codex_Ent_Bacterial_12_Name;", Species = "Bacterium Cerbrus",
            GenusId = "$Codex_Ent_Bacterial_Genus_Name;", Genus = "Bacterium", ScanType = (string)ScanType.Sample
        });
        var catalog = new FakeCatalog();
        var onUIThread = true;
        var posted = new List<Action>();
        using var vm = new ExplorationOverlayViewModel(_state, _store, status: _status)
        {
            // As the dispatcher: at once on the UI thread, queued from any other
            OnUIThread = action =>
            {
                if (onUIThread)
                    action();
                else
                    posted.Add(action);
            }
        };
        vm.Activate();

        onUIThread = false;
        _state.Update(state);                    // the journals are read: posted, the species not named yet
        onUIThread = true;
        await vm.LoadCatalogAsync(catalog);      // the catalogue is read on the UI thread: shown at once
        Assert.NotEmpty(posted);
        foreach (var post in posted)             // the older post runs last
            post();

        var line = Assert.Single(Assert.Single(vm.Exploration.Rows).Species.Items);
        Assert.Equal(("Bacterium Cerbrus", "1/3"), (line.Name, line.Status));
        Assert.Equal("Tir", vm.CurrentSystem.SystemName);
    }

    /// <summary>A store that publishes a newer state right after the current one was read by another thread.</summary>
    private sealed class RacingStore(JournalState older) : IJournalStateStore
    {
        private JournalState _current = older;

        /// <summary>Published by the "journal thread" as soon as the current state is read.</summary>
        public JournalState? Newer { get; set; }

        public Task Published { get; private set; } = Task.CompletedTask;

        public event EventHandler<JournalState>? StateChanged;

        public JournalState CurrentState
        {
            get
            {
                var read = _current;
                if (Newer is { } newer)
                {
                    Newer = null;
                    Published = Task.Run(() => Update(newer));
                    // Time for the newer state to be built first, when nothing keeps it out
                    Published.Wait(TimeSpan.FromMilliseconds(150));
                }
                return read;
            }
        }

        public void Update(JournalState state)
        {
            _current = state;
            StateChanged?.Invoke(this, state);
        }
    }

    [Fact]
    public async Task AStatePublishedWhileTheListIsRebuilt_IsNotOvertakenByTheOlderOne()
    {
        var store = new RacingStore(InSystem("Sol", (1, 2)));
        using var vm = new ExplorationOverlayViewModel(store, _store, status: _status) { OnUIThread = action => action() };
        vm.Activate();
        Assert.Equal("Sol", vm.CurrentSystem.SystemName);

        // Status.json rebuilds the list (a new nearby body) just as the journal publishes the jump to Achenar
        store.Newer = InSystem("Achenar", (3, 1));
        _status.Publish(new GameStatus(default, 0, 0, 1, 2, 3, "Sol 1"));
        await store.Published;

        Assert.Equal("Achenar", vm.CurrentSystem.SystemName);
        Assert.Equal(3, Assert.Single(vm.Exploration.Rows).BodyId);
    }

    [Fact]
    public void Opacity_IsItsOwn()
    {
        using var vm = Create();

        vm.CycleOpacityCommand.Execute(null);

        Assert.Equal(0.75, _store.State.Opacity);
    }
}
