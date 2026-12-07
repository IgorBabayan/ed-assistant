using Avalonia;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>The Exobiology route page: its three columns and the "Exclude collected" filter.</summary>
public sealed class ExobiologyRouteViewModelTests
{
    private static readonly BioPlanet[] Planets =
    [
        new("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", 2, IsCollected: true),
        new("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", 2, IsCollected: false),
        new("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 2", 0, IsCollected: false),
        new("Col 285 Sector II-F b26-5", "Col 285 Sector II-F b26-5 B 6", 4, IsCollected: true)
    ];

    private static BioRoute Route(bool knowsCollected = true) =>
        new("Body search · 4 planets", "link", DateTime.UtcNow, Planets, knowsCollected);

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
    }

    private sealed class FakePicker(string? file) : IBioRouteFilePicker
    {
        public Task<string?> PickCsvAsync(Visual? owner) => Task.FromResult(file);
    }

    private readonly FakeService _service = new();

    private ExobiologyRouteViewModel Create(string? file = null) =>
        new(_service, new FakePicker(file)) { OnUIThread = action => action() };

    [Fact]
    public void ExcludeCollected_IsOnByDefault_AndHidesSampledPlanets()
    {
        _service.Current = Route();
        var vm = Create();

        Assert.True(vm.ExcludeCollected);
        Assert.True(vm.CanExcludeCollected);
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1", "Wregoe DD-T b58-6 A 2" }, vm.Planets.Select(r => r.Body));
        Assert.Equal("2 of 4 planets · 2 sampled hidden", vm.Summary);
    }

    [Fact]
    public void Rows_ShowSystem_Planet_AndBiologicalSignals()
    {
        _service.Current = Route();
        var vm = Create();
        vm.ExcludeCollected = false;

        Assert.Equal(new[]
        {
            ("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", "2", true),
            ("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", "2", false),
            ("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 2", "—", false),
            ("Col 285 Sector II-F b26-5", "Col 285 Sector II-F b26-5 B 6", "4", true)
        }, vm.Planets.Select(r => (r.System, r.Body, r.Signals, r.IsCollected)));
        Assert.NotNull(vm.Planets[0].CollectedTip);
        Assert.Null(vm.Planets[1].CollectedTip);
        Assert.Equal("4 planets in 3 systems", vm.Summary);
    }

    [Fact]
    public void Toggling_SwapsPrebuiltRows_WithoutRebuildingThem()
    {
        _service.Current = Route();
        var vm = Create();
        var open = vm.Planets;

        vm.ExcludeCollected = false;
        var all = vm.Planets;
        vm.ExcludeCollected = true;

        Assert.Same(open, vm.Planets);
        Assert.All(open, row => Assert.Contains(row, all));
    }

    [Fact]
    public void EverythingSampled_SaysSo()
    {
        _service.Current = new BioRoute("r", "link", DateTime.UtcNow, [Planets[0], Planets[3]], knowsCollected: true);
        var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.False(vm.HasPlanets);
        Assert.True(vm.IsFilteredEmpty);

        vm.ExcludeCollected = false;
        Assert.False(vm.IsFilteredEmpty);
        Assert.Equal(2, vm.Planets.Count);
    }

    [Fact]
    public void CsvWithoutGenuses_ShowsEveryPlanet_AndExplainsWhy()
    {
        _service.Current = Route(knowsCollected: false);
        var vm = Create();

        Assert.True(vm.ExcludeCollected);
        Assert.False(vm.CanExcludeCollected);
        Assert.True(vm.HasNoCollectedInfo);
        Assert.Equal(4, vm.Planets.Count);
    }

    [Fact]
    public async Task ImportLink_ShowsTheNewRoute_AndClearsTheBox()
    {
        var vm = Create();
        Assert.False(vm.HasRoute);
        Assert.False(vm.ImportLinkCommand.CanExecute(null));

        vm.LinkText = BioSamples.Link;
        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal(BioSamples.Link, _service.Link);
        Assert.Empty(vm.LinkText);
        Assert.Equal((false, "Imported 4 planets in 3 systems. 2 not sampled yet."), (vm.IsError, vm.Message));
        Assert.True(vm.HasRoute);
        Assert.Equal(2, vm.Planets.Count);
        Assert.Equal("Body search · 4 planets", vm.Title);
    }

    [Fact]
    public async Task FailedImport_KeepsTheLink_AndSaysWhy()
    {
        _service.Result = new BioImportResult(false, "Spansh can't be reached.");
        var vm = Create();
        vm.LinkText = BioSamples.Link;

        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal(BioSamples.Link, vm.LinkText);
        Assert.Equal((true, "Spansh can't be reached."), (vm.IsError, vm.Message));
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public async Task ImportFile_UsesThePickedCsv_OrNothingWhenCancelled()
    {
        var cancelled = Create(file: null);
        await cancelled.ImportFileCommand.ExecuteAsync(null);
        Assert.Null(_service.File);

        var vm = Create(file: "/tmp/bio.csv");
        await vm.ImportFileCommand.ExecuteAsync(null);
        Assert.Equal("/tmp/bio.csv", _service.File);
        Assert.True(vm.HasNoCollectedInfo);
    }

    [Fact]
    public void Clear_EmptiesThePage_AndDispose_StopsListening()
    {
        _service.Current = Route();
        var vm = Create();

        vm.ClearCommand.Execute(null);

        Assert.False(vm.HasRoute);
        Assert.Empty(vm.Planets);
        Assert.Empty(vm.Summary);

        vm.Dispose();
        Assert.Equal(0, _service.Listeners);
    }
}
