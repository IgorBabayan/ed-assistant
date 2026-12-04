using Avalonia;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Spansh.Routes;
using ED.Assistant.Plugins.Spansh.Services;
using ED.Assistant.Plugins.Spansh.ViewModels;

namespace ED.Assistant.Tests.Spansh;

/// <summary>The Expedition page, its overlay block, and the texts they share.</summary>
public sealed class ExpeditionViewModelTests
{
    private static readonly ExpeditionStop[] Stops =
    [
        new("Sol", 0, [new ExpeditionBody("Sol 3", "Earth-like world", 1_200_000), new ExpeditionBody("Sol 4", "Water world", 800_000)]),
        new("Alpha Centauri", 1, [new ExpeditionBody("Alpha Centauri A 2", "Rocky body", 19_010_800, "Stratum Tectonicas")]),
        new("Sirius", 3, [])
    ];

    private static Expedition Route(params string[] visited) =>
        new("Road to Riches · 3 systems", ExpeditionKind.RoadToRiches, "link", DateTime.UtcNow, Stops, visited);

    private sealed class FakeService : IExpeditionService
    {
        public Expedition? Current { get; set; }
        public event EventHandler? Changed;
        public string? Link { get; private set; }
        public string? File { get; private set; }
        public ImportResult Result { get; set; } = new(true, "Imported 3 systems.");
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public void Set(Expedition? expedition) { Current = expedition; Changed?.Invoke(this, EventArgs.Empty); }

        public Task<ImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
        {
            Link = link;
            if (Result.IsSuccess) Set(Route());
            return Task.FromResult(Result);
        }

        public Task<ImportResult> ImportFileAsync(string path, CancellationToken cancellationToken = default)
        {
            File = path;
            if (Result.IsSuccess) Set(Route());
            return Task.FromResult(Result);
        }

        public void Clear() => Set(null);
        public void SetVisited(string system, bool visited) => Set(Current?.WithVisited(system, visited));
    }

    private sealed class FakePicker(string? file) : IRouteFilePicker
    {
        public Task<string?> PickCsvAsync(Visual? owner) => Task.FromResult(file);
    }

    private readonly FakeService _service = new();

    private ExpeditionViewModel Create(string? file = null) =>
        new(_service, new FakePicker(file)) { OnUIThread = action => action() };

    [Fact]
    public void Display_Texts()
    {
        var display = ExpeditionDisplay.From(Route("Sol"));

        Assert.Equal(("Road to Riches", "Road to Riches · 3 systems"), (display.Kind, display.Title));
        Assert.Equal("1 / 3 systems · 2 M of 21.01 M", display.Progress);
        Assert.Equal(("Alpha Centauri", "1 jump · 1 body · 19.01 M"), (display.NextSystem, display.NextDetail));
        Assert.Equal("3 jumps", ExpeditionDisplay.StopSummary(Stops[2]));
        Assert.Equal("1.5 B", ExpeditionDisplay.Credits(1_500_000_000));

        var done = ExpeditionDisplay.From(Route("Sol", "Alpha Centauri", "Sirius"));
        Assert.True(done.IsComplete);
        Assert.Equal(("", "Route complete"), (done.NextSystem, done.NextDetail));

        Assert.Same(ExpeditionDisplay.Hidden, ExpeditionDisplay.From(null));
        Assert.False(ExpeditionDisplay.Hidden.IsVisible);
    }

    [Fact]
    public void BodyColumn_FullNames_WithTypeOrSpecies()
    {
        Assert.Equal(
            new[] { new ExpeditionBodyRow("Sol 3", "Earth-like world"), new ExpeditionBodyRow("Sol 4", "Water world") },
            new ExpeditionStopRow(0, Stops[0]).Bodies);
        Assert.Equal(new ExpeditionBodyRow("Alpha Centauri A 2", "Stratum Tectonicas"), Assert.Single(new ExpeditionStopRow(1, Stops[1]).Bodies));
        Assert.Empty(new ExpeditionStopRow(2, Stops[2]).Bodies);
    }

    [Fact]
    public void Overlay_NextStopToCopy_ThenDone_ThenNothing()
    {
        var section = new ExpeditionOverlaySection(_service);
        Assert.Null(section.Current);

        _service.Current = Route("Sol");
        var running = section.Current!;
        Assert.Equal(("EXPEDITION", "Alpha Centauri", true), (running.Title, running.Headline, running.CopyHeadline));
        Assert.Equal(new[] { "1 jump · 1 body · 19.01 M", "1 / 3 systems · 2 M of 21.01 M" }, running.Lines);

        _service.Current = Route("Sol", "Alpha Centauri", "Sirius");
        var done = section.Current!;
        Assert.Equal(("Route complete", false), (done.Headline, done.CopyHeadline));

        // The host listens through the section: it follows the service
        var changes = 0;
        EventHandler count = (_, _) => changes++;
        section.Changed += count;
        _service.Clear();
        section.Changed -= count;
        Assert.Equal((1, 0), (changes, _service.Listeners));
    }

    [Fact]
    public void Page_ShowsTheSavedRoute_WithTheNextStopMarked()
    {
        _service.Current = Route("Sol");
        using var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.Equal(new[] { "Sol", "Alpha Centauri", "Sirius" }, vm.Stops.Select(r => r.System));
        Assert.Equal(new[] { true, false, false }, vm.Stops.Select(r => r.IsVisited));
        Assert.Equal(new[] { false, true, false }, vm.Stops.Select(r => r.IsNext));
        Assert.Equal(("1", "0 jumps", "2 M", "Mark as not visited"), (vm.Stops[0].Number, vm.Stops[0].Jumps, vm.Stops[0].Value, vm.Stops[0].ToggleTip));
        Assert.Equal(new[] { "Sol 3", "Sol 4" }, vm.Stops[0].Bodies.Select(b => b.Name));
        Assert.Empty(vm.Stops[2].Bodies);
    }

    [Fact]
    public void Ticking_KeepsTheRows_OnlyTheMarksMove()
    {
        _service.Current = Route();
        using var vm = Create();
        var rows = vm.Stops;

        _service.Set(Route("Sol", "Alpha Centauri"));

        Assert.Same(rows, vm.Stops);
        Assert.Equal(new[] { true, true, false }, vm.Stops.Select(r => r.IsVisited));
        Assert.True(vm.Stops[2].IsNext);

        // A new route builds new rows
        vm.Show(new Expedition("Other", ExpeditionKind.Route, "x", DateTime.UtcNow, [new ExpeditionStop("Achenar", 0, [])]));
        Assert.Equal("Achenar", Assert.Single(vm.Stops).System);

        vm.Show(null);
        Assert.Empty(vm.Stops);
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public void SortByValue_CyclesHighestLowestRoute_NextStaysOnTheRoute()
    {
        // Values: Sol 2 M, Alpha Centauri 19.01 M, Sirius none
        _service.Current = Route("Sol");
        using var vm = Create();
        var routeRows = vm.Stops;
        Assert.Equal(("VALUE", StopOrder.Route, false), (vm.ValueHeader, vm.Order, vm.IsSortedByValue));

        vm.SortByValueCommand.Execute(null);
        Assert.Equal(new[] { "Alpha Centauri", "Sol", "Sirius" }, vm.Stops.Select(r => r.System));
        Assert.Equal(("VALUE ↓", "Sort by value, lowest first", true), (vm.ValueHeader, vm.ValueHeaderTip, vm.IsSortedByValue));
        // Route numbers and the next stop don't move with the sort
        Assert.Equal(new[] { "2", "1", "3" }, vm.Stops.Select(r => r.Number));
        Assert.True(vm.Stops[0].IsNext);

        vm.SortByValueCommand.Execute(null);
        Assert.Equal(new[] { "Sirius", "Sol", "Alpha Centauri" }, vm.Stops.Select(r => r.System));
        Assert.Equal("VALUE ↑", vm.ValueHeader);

        vm.SortByValueCommand.Execute(null);
        Assert.Same(routeRows, vm.Stops);
        Assert.Equal(("VALUE", "Sort by value, highest first"), (vm.ValueHeader, vm.ValueHeaderTip));
    }

    [Fact]
    public void Sorted_TicksKeepTheOrder_ANewRouteIsSortedToo()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.SortByValueCommand.Execute(null);
        var sorted = vm.Stops;

        _service.Set(Route("Sol"));
        Assert.Same(sorted, vm.Stops);
        Assert.Equal(new[] { false, true, false }, vm.Stops.Select(r => r.IsVisited));
        Assert.Equal("Alpha Centauri", Assert.Single(vm.Stops, r => r.IsNext).System);

        // Equal values keep their route order
        vm.Show(new Expedition("Other", ExpeditionKind.Route, "x", DateTime.UtcNow,
            [new ExpeditionStop("A", 0, []), new ExpeditionStop("B", 1, []), new ExpeditionStop("C", 1, [new ExpeditionBody("C 1", "Water world", 5)])]));
        Assert.Equal(new[] { "C", "A", "B" }, vm.Stops.Select(r => r.System));
    }

    [Fact]
    public async Task ImportLink_ClearsTheBox_AndSaysWhatHappened()
    {
        using var vm = Create();
        Assert.False(vm.ImportLinkCommand.CanExecute(null));

        vm.LinkText = "https://spansh.co.uk/riches/results/abc";
        Assert.True(vm.ImportLinkCommand.CanExecute(null));
        await vm.ImportLinkCommand.ExecuteAsync(null);

        Assert.Equal("https://spansh.co.uk/riches/results/abc", _service.Link);
        Assert.Equal(string.Empty, vm.LinkText);
        Assert.Equal(("Imported 3 systems.", false), (vm.Message, vm.IsError));
        Assert.False(vm.IsBusy);
        Assert.True(vm.HasRoute);

        _service.Result = new ImportResult(false, "Spansh can't be reached.");
        vm.LinkText = "abcdefgh";
        await vm.ImportLinkCommand.ExecuteAsync(null);
        Assert.Equal(("abcdefgh", "Spansh can't be reached.", true), (vm.LinkText, vm.Message, vm.IsError));
    }

    [Fact]
    public async Task ImportFile_CancelDoesNothing()
    {
        using var cancelled = Create(file: null);
        await cancelled.ImportFileCommand.ExecuteAsync(null);
        Assert.Null(_service.File);

        using var vm = Create(file: "/routes/riches.csv");
        await vm.ImportFileCommand.ExecuteAsync(null);
        Assert.Equal("/routes/riches.csv", _service.File);
        Assert.Equal(new[] { "*.csv" }, RouteFilePicker.Patterns);
    }

    [Fact]
    public void ToggleAndClear_GoThroughTheService()
    {
        _service.Current = Route();
        using var vm = Create();

        vm.ToggleVisitedCommand.Execute(vm.Stops[1]);
        Assert.True(_service.Current!.IsVisited("Alpha Centauri"));
        Assert.True(vm.Stops[1].IsVisited);
        vm.ToggleVisitedCommand.Execute(null);

        vm.ClearCommand.Execute(null);
        Assert.Null(_service.Current);
        Assert.Empty(vm.Stops);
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
