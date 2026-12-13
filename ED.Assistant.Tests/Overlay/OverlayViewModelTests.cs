using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.State;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Route;
using ED.Assistant.Domain.Session;
using ED.Assistant.Domain.Status;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Tests.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The overlay window's content: system, its planets, route, sampling, session, opacity and pin.</summary>
public sealed class OverlayViewModelTests
{
    private const string Bio = "$SAA_SignalType_Biological;";

    private sealed class MemoryOverlayStore : IOverlayStateStore
    {
        public OverlayState State { get; private set; } = new();
        public OverlayState Load() => State;
        public void Save(OverlayState state) => State = state;
    }

    private sealed class FakeRoute : IRouteTracker
    {
        public RouteProgress? Current { get; set; }
        public event EventHandler<RouteProgress?>? ProgressChanged;
        public int Listeners => ProgressChanged?.GetInvocationList().Length ?? 0;
        public void Publish(RouteProgress? progress) { Current = progress; ProgressChanged?.Invoke(this, progress); }
        public void OnJournal(long? currentSystemAddress, FSDJumpEvent? lastJump) { }
    }

    private sealed class FakeSample : ISampleDistanceTracker
    {
        public SampleProgress? Current { get; set; }
        public event EventHandler<SampleProgress?>? ProgressChanged;
        public void Publish(SampleProgress? progress) { Current = progress; ProgressChanged?.Invoke(this, progress); }
        public Task OnSamplesAsync(IEnumerable<SampleAlert> samples, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeUnsold : IUnsoldDataService
    {
        public decimal? UnsoldOrganicValue { get; set; }
        public decimal Collected { get; set; }
        public decimal CollectedSince(DateTime start) => Collected;
        public event EventHandler? Changed;
        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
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

    private sealed class FakeSection : IPluginOverlaySection
    {
        public PluginOverlayContent? Current { get; set; }
        public bool Throws { get; set; }
        public event EventHandler? Changed;
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;
        PluginOverlayContent? IPluginOverlaySection.Current => Throws ? throw new InvalidOperationException("broken plugin") : Current;
        public void Publish(PluginOverlayContent? content) { Current = content; Changed?.Invoke(this, EventArgs.Empty); }
    }

    private readonly JournalStateStore _state = new();
    private readonly MemoryOverlayStore _store = new();
    private readonly FakeRoute _route = new();
    private readonly FakeSample _sample = new();
    private readonly FakeUnsold _unsold = new();
    private readonly FakeSection _section = new();
    private readonly FakeSection _broken = new() { Throws = true };

    private OverlayViewModel Create() =>
        new(_state, _store, _route, _sample, _unsold, [_section, _broken]) { OnUIThread = action => action() };

    private const long Address = 1;

    private static JournalState InSystem(string name, params (int Body, int Fss, int Saa)[] bodies)
    {
        var state = new JournalState
        {
            FSDJump = new FSDJumpEvent { StarSystem = name, SystemAddress = Address },
            Session = new SessionStats(DateTime.UtcNow.AddHours(-2)) { OrganicEarnings = 100_000_000 }
        };
        foreach (var (body, fss, saa) in bodies)
        {
            if (fss > 0)
                state.FSSSignals[body] = new FSSBodySignalsEvent { BodyId = body, SystemAddress = Address, BodyName = $"{name} {body}", Signals = [new SignalItem { TypeId = Bio, Count = fss }] };
            if (saa > 0)
                state.SAASignals[body] = new SAASignalsFoundEvent { BodyId = body, SystemAddress = Address, BodyName = $"{name} {body}", Signals = [new SignalItem { TypeId = Bio, Count = saa }] };
        }
        return state;
    }

    [Fact]
    public void System_BeforeTheGame_IsWaiting()
    {
        Assert.Same(OverlaySystemDisplay.Waiting, OverlaySystemDisplay.From(new JournalState()));
        Assert.True(OverlaySystemDisplay.Waiting.IsWaiting);
        Assert.False(OverlaySystemDisplay.From(InSystem("Sol")).IsWaiting);
        Assert.Equal("Sol", OverlaySystemDisplay.From(InSystem("Sol")).SystemName);
    }

    [Fact]
    public void Exploration_CountsBiologyOncePerBody_KeepingTheSurfaceScan()
    {
        // Body 1: FSS says 2, the surface scan finds 3; body 2: FSS only; body 3: nothing biological
        _state.Update(InSystem("Byeia Aod OR-N d6-8", (1, 2, 3), (2, 4, 0), (3, 0, 0)));
        using var vm = Create();

        vm.Activate();

        Assert.Equal("7", vm.Exploration.BioSignalText);
        Assert.Equal(new[] { 1, 2 }, vm.Exploration.Rows.Select(r => r.BodyId).Order());
        Assert.Equal(new[] { 3, 4 }, vm.Exploration.Rows.Select(r => r.BioTotal).Order());
        Assert.All(vm.Exploration.Rows, row => Assert.False(row.ShowsMapping));
    }

    [Fact]
    public void Exploration_FollowsTheJournal_AndAnUnchangedListIsNotPostedAgain()
    {
        _state.Update(InSystem("Sol", (1, 2, 0)));
        var posts = 0;
        using var vm = new OverlayViewModel(_state, _store) { OnUIThread = action => { posts++; action(); } };
        vm.Activate();
        var first = vm.Exploration;
        var afterActivate = posts;

        _state.Update(InSystem("Sol", (1, 2, 0)));   // same content: nothing posted
        Assert.Same(first, vm.Exploration);
        Assert.Equal(afterActivate, posts);

        _state.Update(InSystem("Achenar"));
        Assert.False(vm.Exploration.HasRows);
        Assert.Equal(0, vm.Exploration.BioSignalCount);
    }

    [Fact]
    public void Status_TheBodyAtHandIsHighlighted_AndTheSurfaceScannerShowsMapping_OnlyWithTheExplorerPlugin()
    {
        var status = new FakeStatus();
        _state.Update(InSystem("Sol", (1, 2, 0)));
        using var vm = new OverlayViewModel(_state, _store, status: status) { OnUIThread = action => action() };
        vm.Activate();
        Assert.Equal(1, status.Listeners);

        status.Publish(new GameStatus(default, 0, 0, null, null, null, "Sol 1", GuiFocus: GameStatus.SurfaceScannerFocus));

        var row = Assert.Single(vm.Exploration.Rows);
        Assert.True(row.IsCurrent);
        // Without the Explorer plugin there is no mapping column
        Assert.Equal(OverlayMapping.Hidden, row.Mapping);

        vm.Deactivate();
        Assert.Equal(0, status.Listeners);
    }

    [Fact]
    public void Status_OnlyANewFocusRebuildsTheList()
    {
        var status = new FakeStatus();
        _state.Update(InSystem("Sol", (1, 2, 0)));
        var posts = 0;
        using var vm = new OverlayViewModel(_state, _store, status: status) { OnUIThread = action => { posts++; action(); } };
        vm.Activate();
        status.Publish(new GameStatus(default, 0, 0, 1, 2, 3, "Sol 1"));
        var afterFirst = posts;

        // Flying around the same body: Status.json changes, the list doesn't
        for (var i = 0; i < 10; i++)
            status.Publish(new GameStatus(default, (uint)i, 0, i, i, 3, "Sol 1", FuelMain: i));

        Assert.Equal(afterFirst, posts);
    }

    [Fact]
    public void Pin_IsOnByDefault_TogglesAndIsSaved()
    {
        using var vm = Create();
        Assert.True(vm.IsPinned);

        vm.TogglePinCommand.Execute(null);
        Assert.False(vm.IsPinned);
        Assert.False(_store.State.IsPinned);
        Assert.Equal("Pin: keep it above other windows", vm.PinText);

        // The next window opens as it was left
        using var next = Create();
        Assert.False(next.IsPinned);
        next.TogglePinCommand.Execute(null);
        Assert.True(_store.State.IsPinned);
    }

    [Fact]
    public void WithoutTheExplorerPlugin_TheWindowIsCompact()
    {
        using var vm = Create();
        Assert.False(vm.IsExplorerActive);
        Assert.Equal(OverlayViewModel.CompactWidth, vm.WindowWidth);
    }

    [Fact]
    public async Task ExplorerPlugin_ShowsMappingAndEveryPlanet_WhileItRuns()
    {
        var folder = Directory.CreateTempSubdirectory("ed-assistant-overlay-");
        try
        {
            var root = Path.Combine(folder.FullName, "plugins");
            PluginTestFiles.CreateInstalledPlugin(root, key: OverlayViewModel.ExplorerPluginKey);
            using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(root), _ => [new TestPlugin("explorer")]);

            var state = InSystem("Sol", (1, 2, 0));
            state.Scans[1] = new ScanEvent { BodyId = 1, BodyName = "Sol 1", SystemAddress = Address, PlanetClass = "Rocky body" };
            state.Scans[2] = new ScanEvent { BodyId = 2, BodyName = "Sol 2", SystemAddress = Address, PlanetClass = "Icy body" };
            state.MappedBodies.Add(2);
            _state.Update(state);

            using var vm = new OverlayViewModel(_state, _store, runtime: runtime) { OnUIThread = action => action() };
            vm.Activate();
            Assert.Single(vm.Exploration.Rows);   // biology only

            await runtime.LoadAsync(OverlayViewModel.ExplorerPluginKey);
            Assert.True(vm.IsExplorerActive);
            Assert.Equal(OverlayViewModel.ExplorerWidth, vm.WindowWidth);
            Assert.True(vm.Exploration.ShowsMapping);
            Assert.Equal("2", vm.Exploration.PlanetText);
            Assert.Equal(OverlayMapping.Mapped, vm.Exploration.Rows.Single(r => r.BodyId == 2).Mapping);
            Assert.Equal(OverlayMapping.NotMapped, vm.Exploration.Rows.Single(r => r.BodyId == 1).Mapping);

            await runtime.UnloadAsync(OverlayViewModel.ExplorerPluginKey);
            Assert.False(vm.IsExplorerActive);
            Assert.False(vm.Exploration.ShowsMapping);
            Assert.Single(vm.Exploration.Rows);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Activate_ShowsWhatIsKnown_AndFollowsChanges()
    {
        _route.Current = new RouteProgress(new NavRouteEntry("Colonia", 9, "K", 0, 0, 0), 23, 812,
            [new NavRouteEntry("Sirius", 2, "A", 0, 0, 0)], 1, 6);
        _unsold.UnsoldOrganicValue = 180_000_000;
        _state.Update(InSystem("Sol", (1, 2, 0)));
        using var vm = Create();

        vm.Activate();

        Assert.Equal("Sol", vm.CurrentSystem.SystemName);
        Assert.Equal("Next: Sirius (A · Scoop)", vm.NextJump);
        Assert.True(vm.Session.IsAtRisk);
        Assert.False(vm.Sample.IsVisible);

        _state.Update(InSystem("Achenar"));
        _sample.Publish(new SampleProgress("Stratum Tectonicas", "x", "", 1, 500, 120));
        _route.Publish(null);

        Assert.Equal("Achenar", vm.CurrentSystem.SystemName);
        Assert.True(vm.Sample.IsVisible);
        Assert.False(vm.Route.IsVisible);
        Assert.Equal(string.Empty, vm.NextJump);
    }

    [Fact]
    public void Deactivate_StopsListening()
    {
        using var vm = Create();
        vm.Activate();
        vm.Activate();   // twice: still one listener
        Assert.Equal(1, _route.Listeners);

        vm.Deactivate();
        _state.Update(InSystem("Achenar"));
        _unsold.Raise();

        Assert.Equal(0, _route.Listeners);
        Assert.Equal(OverlaySystemDisplay.Waiting, vm.CurrentSystem);
    }

    [Fact]
    public void UnsoldValue_ChangeIsShown()
    {
        _state.Update(InSystem("Sol"));
        using var vm = Create();
        vm.Activate();
        Assert.False(vm.Session.IsAtRisk);

        _unsold.UnsoldOrganicValue = 75_000_000;
        _unsold.Raise();

        Assert.Equal("75 M", vm.Session.Unsold);
        Assert.True(vm.Session.IsAtRisk);
    }

    [Fact]
    public void CollectedSamples_AreShownAsEarned()
    {
        _state.Update(InSystem("Sol"));   // 100 M sold this session
        using var vm = Create();
        vm.Activate();
        Assert.Equal("100 M", vm.Session.Earned);

        _unsold.UnsoldOrganicValue = 75_000_000;
        _unsold.Collected = 50_000_000;
        _unsold.Raise();

        Assert.Equal("150 M", vm.Session.Earned);
    }

    [Fact]
    public void Opacity_StepsAndIsSaved()
    {
        using var vm = Create();
        Assert.Equal(OverlayState.DefaultOpacity, vm.Opacity);

        vm.CycleOpacityCommand.Execute(null);

        Assert.Equal((0.75, 0.75), (vm.Opacity, _store.State.Opacity));
        Assert.Equal("Opacity 75%", vm.OpacityText);
    }

    [Fact]
    public void PluginSections_ShownWhileOpen_ABrokenPluginOnlyLosesItsOwn()
    {
        var block = new PluginOverlayContent("EXPEDITION", "Sirius", ["2 jumps", "1 / 2 systems"], CopyHeadline: true);
        _section.Current = block;
        using var vm = Create();
        Assert.False(vm.HasPluginSections);

        vm.Activate();
        Assert.Same(block, Assert.Single(vm.PluginSections));
        Assert.True(vm.HasPluginSections);

        _section.Publish(null);
        Assert.Empty(vm.PluginSections);
        Assert.False(vm.HasPluginSections);

        vm.Deactivate();
        Assert.Equal((0, 0), (_section.Listeners, _broken.Listeners));
        _section.Publish(block);
        Assert.Empty(vm.PluginSections);
    }

    [Fact]
    public void PluginSections_NoneRegistered()
    {
        using var vm = new OverlayViewModel(_state, _store) { OnUIThread = action => action() };
        vm.Activate();
        Assert.Empty(vm.PluginSections);
    }

    [Fact]
    public async Task PluginSections_FollowThePluginsLoadedAndUnloaded()
    {
        var folder = Directory.CreateTempSubdirectory("ed-assistant-overlay-");
        try
        {
            var root = Path.Combine(folder.FullName, "plugins");
            PluginTestFiles.CreateInstalledPlugin(root);
            var fromPlugin = new FakeSection { Current = new PluginOverlayContent("EXPEDITION", "Sirius", []) };
            using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(root),
                _ => [new TestPlugin("spansh", (s, _) => s.AddSingleton<IPluginOverlaySection>(fromPlugin))]);
            var hostBlock = new PluginOverlayContent("MISSIONS", "2 active", []);
            _section.Current = hostBlock;
            using var vm = new OverlayViewModel(_state, _store, pluginSections: [_section], runtime: runtime)
                { OnUIThread = action => action() };
            vm.Activate();
            Assert.Same(hostBlock, Assert.Single(vm.PluginSections));

            // Installed or enabled while the overlay is open: its block shows at once and follows its changes
            await runtime.LoadAsync(PluginTestFiles.Key);
            Assert.Equal(new[] { "MISSIONS", "EXPEDITION" }, vm.PluginSections.Select(p => p.Title));
            Assert.Equal(1, fromPlugin.Listeners);

            // Unloaded: its block goes and the overlay lets go of it
            await runtime.UnloadAsync(PluginTestFiles.Key);
            Assert.Same(hostBlock, Assert.Single(vm.PluginSections));
            Assert.Equal(0, fromPlugin.Listeners);
            Assert.Equal(1, _section.Listeners);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
