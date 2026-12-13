using ED.Assistant.Plugins.TradeRoute.Routes;
using ED.Assistant.Plugins.TradeRoute.Services;
using ED.Assistant.Plugins.TradeRoute.ViewModels;
using ED.Assistant.Tests.MarketConnector;
using static ED.Assistant.Tests.TradeRoute.MilkRunSamples;

namespace ED.Assistant.Tests.TradeRoute;

/// <summary>The Trade route page: one card per loop as Spansh groups them, each opening to its hops.</summary>
public sealed class TradeRouteViewModelTests
{
    private static MilkRun Route()
    {
        SpanshMilkRunFormat.ParseResults(Utf8(Results), out var loops, out _);
        return new MilkRun("Milk run · 2 loops", Link, Imported, loops);
    }

    private static readonly DateTime Imported = new(2026, 12, 13, 8, 16, 4, DateTimeKind.Utc);

    private sealed class FakeService : ITradeRouteService
    {
        public MilkRun? Current { get; set; }
        public event EventHandler? Changed;
        public string? Link { get; private set; }
        public TradeImportResult Result { get; set; } = new(true, "Imported 2 loops. The best makes 18,306 Cr per tonne a lap.");
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Set(MilkRun? route) { Current = route; Changed?.Invoke(this, EventArgs.Empty); }

        public Task<TradeImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
        {
            Link = link;
            if (Result.IsSuccess) Set(Route());
            return Task.FromResult(Result);
        }

        public void Clear() => Set(null);
    }

    private readonly FakeService _service = new();
    private readonly MemorySettings<TradeRouteViewState> _viewState = new(new TradeRouteViewState());
    private DateTimeOffset _now = Now;

    private TradeRouteViewModel Create() => new(_service, _viewState, () => _now) { OnUIThread = action => action() };

    [Fact]
    public void NoRoute_ShowsTheHint_NoLoops()
    {
        using var vm = Create();

        Assert.False(vm.HasRoute);
        Assert.False(vm.HasLoops);
        Assert.Empty(vm.Loops);
        Assert.Equal(string.Empty, vm.Summary);
    }

    [Fact]
    public void Loops_AreGroupedLikeSpansh_OneCardEach()
    {
        _service.Current = Route();
        using var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.Equal("2 loops · best 18,306 Cr/t a lap", vm.Summary);
        Assert.Equal("Imported " + Imported.ToLocalTime().ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture), vm.Title);

        // "Loop 1: 18,306 Cr per tonne per lap / 9,153 Cr per tonne per hop on average, 32.25 LY a lap"
        var loop = vm.Loops[0];
        Assert.Equal(("LOOP 1", "9,153 CR PER TONNE PER HOP · 32.25 LY A LAP · 2 HOPS", "18,306 Cr/t a lap"),
            (loop.Title, loop.Subtitle, loop.ProfitText));
        Assert.Equal("LOOP 2", vm.Loops[1].Title);

        // The table rows: From, To, Distance, Commodity, Buy, Sell, Profit, Supply, Demand, Prices updated
        Assert.Equal(new[]
            {
                ("Dove Enigma", "Colonia", "Bolden's Enterprise", "Tir", "16.13", "Silver", "34,269", "49,038", "14,769", "1,132", "1,700", "1 day ago"),
                ("Bolden's Enterprise", "Tir", "Dove Enigma", "Colonia", "16.13", "Agronomic Treatment", "4,929", "8,466", "3,537", "1,854", "36", "4 hours ago")
            },
            loop.Hops.Select(h => (h.SourceStation, h.SourceSystem, h.DestinationStation, h.DestinationSystem, h.Distance, h.Commodity,
                h.BuyPrice, h.SellPrice, h.Profit, h.Supply, h.Demand, h.Updated)));
        Assert.Contains("Dove Enigma", loop.Hops[0].UpdatedTip);
    }

    [Fact]
    public async Task NewImport_OpensOnlyTheBestLoop_AndKeepsThat()
    {
        await _viewState.SaveAsync(new TradeRouteViewState { ExpandedLoops = [1] });
        using var vm = Create();

        _service.Set(Route());
        await vm.SavingViewState;

        Assert.Equal(new[] { true, false }, vm.Loops.Select(l => l.IsExpanded));
        Assert.Equal(new[] { 0 }, _viewState.Current.ExpandedLoops);
    }

    [Fact]
    public async Task OpenLoops_StayAsLeft_ForTheNextVisitAndRun()
    {
        _service.Current = Route();
        using (var vm = Create())
        {
            vm.Loops[0].ToggleCommand.Execute(null);
            vm.Loops[1].ToggleCommand.Execute(null);
            await vm.SavingViewState;
        }

        Assert.Equal(new[] { 1 }, _viewState.Current.ExpandedLoops);

        // The page built again (plugin reloaded, next run) opens the loops as they were left
        using var again = Create();
        Assert.Equal(new[] { false, true }, again.Loops.Select(l => l.IsExpanded));
    }

    [Fact]
    public void RestoringTheLoops_SavesNothing()
    {
        var saves = 0;
        _viewState.Changed += (_, _) => saves++;
        _service.Current = Route();

        using var vm = Create();

        Assert.Equal(0, saves);
    }

    [Fact]
    public async Task ToggleAll_OpensEveryLoop_ThenClosesThem_SavingOnce()
    {
        _service.Current = Route();
        using var vm = Create();
        var saves = 0;
        _viewState.Changed += (_, _) => saves++;

        vm.ToggleAllCommand.Execute(null);
        await vm.SavingViewState;
        Assert.All(vm.Loops, l => Assert.True(l.IsExpanded));
        Assert.Equal(new[] { 0, 1 }, _viewState.Current.ExpandedLoops);
        Assert.Equal(1, saves);

        vm.ToggleAllCommand.Execute(null);
        await vm.SavingViewState;
        Assert.All(vm.Loops, l => Assert.False(l.IsExpanded));
        Assert.Empty(_viewState.Current.ExpandedLoops);
    }

    [Fact]
    public void SameRoute_KeepsItsRows()
    {
        _service.Current = Route();
        using var vm = Create();
        var loops = vm.Loops;

        _service.Set(_service.Current);

        Assert.Same(loops, vm.Loops);
    }

    [Fact]
    public void ShowingThePageAgain_AgesThePrices()
    {
        _service.Current = Route();
        using var vm = Create();
        var hop = vm.Loops[0].Hops[0];
        var raised = 0;
        hop.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(TradeHopRow.Updated) ? 1 : 0;

        _now = Now.AddMinutes(10);
        vm.OnNavigatedTo();
        Assert.Equal(0, raised);

        _now = Now.AddHours(12);
        vm.OnNavigatedTo();
        Assert.Equal("2 days ago", hop.Updated);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task ImportLink_ShowsTheLoops_ClearsTheLink_AndSaysSo()
    {
        using var vm = Create();
        vm.LinkText = Link;

        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal(Link, _service.Link);
        Assert.Equal(string.Empty, vm.LinkText);
        Assert.Equal(2, vm.Loops.Count);
        Assert.Equal((false, "Imported 2 loops. The best makes 18,306 Cr per tonne a lap."), (vm.IsError, vm.Message));
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FailedImport_KeepsTheLink_AndSaysWhy()
    {
        _service.Result = new TradeImportResult(false, "Spansh can't be reached.");
        using var vm = Create();
        vm.LinkText = "https://spansh.co.uk/milk-run/results/x";

        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal("https://spansh.co.uk/milk-run/results/x", vm.LinkText);
        Assert.Equal((true, "Spansh can't be reached."), (vm.IsError, vm.Message));
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public void ImportLink_NeedsALink()
    {
        using var vm = Create();

        Assert.False(vm.ImportLinkCommand.CanExecute(null));
        vm.LinkText = Link;
        Assert.True(vm.ImportLinkCommand.CanExecute(null));
    }

    [Fact]
    public void Clear_EmptiesThePage()
    {
        _service.Current = Route();
        using var vm = Create();

        vm.ClearCommand.Execute(null);

        Assert.False(vm.HasRoute);
        Assert.Empty(vm.Loops);
        Assert.Equal(string.Empty, vm.Summary);
        Assert.Equal(string.Empty, vm.Title);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var vm = Create();
        Assert.Equal(1, _service.Listeners);

        vm.Dispose();

        Assert.Equal(0, _service.Listeners);
    }

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(59 * 60, "59 minutes ago")]
    [InlineData(4 * 3600 + 59 * 60, "4 hours ago")]
    [InlineData(38 * 3600, "1 day ago")]
    [InlineData(3 * 86400, "3 days ago")]
    [InlineData(65 * 86400, "2 months ago")]
    [InlineData(800 * 86400, "2 years ago")]
    public void Age_LikeSpansh(int seconds, string text) =>
        Assert.Equal(text, TradeTexts.Age(Now.AddSeconds(-seconds), Now));

    [Fact]
    public void Age_Unknown_WhenSpanshDoesntSay() => Assert.Equal("unknown", TradeTexts.Age(null, Now));
}
