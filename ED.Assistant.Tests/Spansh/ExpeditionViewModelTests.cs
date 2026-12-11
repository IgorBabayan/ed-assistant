using System.Collections.Specialized;
using Avalonia;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Spansh.Routes;
using ED.Assistant.Plugins.Spansh.Services;
using ED.Assistant.Plugins.Spansh.ViewModels;
using ED.Assistant.Tests.MarketConnector;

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

    private readonly MemorySettings<ExpeditionViewState> _viewState = new(new ExpeditionViewState());

    private ExpeditionViewModel Create(string? file = null) =>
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

        Assert.Equal(new ExpeditionViewState { IsNotVisitedExpanded = false, IsVisitedExpanded = true }, _viewState.Current);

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

    private static string[] Names(IEnumerable<ExpeditionStopRow> rows) => rows.Select(r => r.System).ToArray();

    [Fact]
    public void Page_SplitsTheRoute_NextStopFirst_LastVisitedFirst()
    {
        _service.Current = Route("Sirius", "Sol");
        using var vm = Create();

        Assert.True(vm.HasRoute);
        Assert.Equal(new[] { "Alpha Centauri" }, Names(vm.NotVisited));
        // The last visited comes first
        Assert.Equal(new[] { "Sol", "Sirius" }, Names(vm.Visited));
        Assert.Equal((1, 2, "1 system", "2 systems"), (vm.NotVisitedCount, vm.VisitedCount, vm.NotVisitedSummary, vm.VisitedSummary));

        var sol = vm.Visited[0];
        Assert.Equal(("1", "0 jumps", "2 M", true), (sol.Number, sol.Jumps, sol.Value, sol.IsLastVisited));
        Assert.Equal(new[] { "Sol 3", "Sol 4" }, sol.Bodies.Select(b => b.Name));
        Assert.Empty(vm.Visited[1].Bodies);
        Assert.True(vm.NotVisited[0].IsNext);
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
        _service.Current = new Expedition("Road", ExpeditionKind.RoadToRiches, "link", DateTime.UtcNow,
            [.. Stops, new ExpeditionStop("Vega", 2, [])], ["Sol", "Alpha Centauri"]);
        using var vm = Create();

        Assert.Equal(new[] { true, false }, vm.NotVisited.Select(r => r.CanToggle));
        Assert.Equal(new[] { true, false }, vm.Visited.Select(r => r.CanToggle));
        Assert.Equal(new[] { "Mark as visited", "Only the next stop can be marked as visited" }, vm.NotVisited.Select(r => r.ToggleTip));
        Assert.Equal(new[] { "Mark as not visited", "Only the last visited system can be marked as not visited" }, vm.Visited.Select(r => r.ToggleTip));

        // A row that isn't a head is left alone
        vm.ToggleVisitedCommand.Execute(vm.NotVisited[1]);
        vm.ToggleVisitedCommand.Execute(vm.Visited[1]);
        vm.ToggleVisitedCommand.Execute(null);
        Assert.Equal(new[] { "Sirius", "Vega" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));
    }

    [Fact]
    public void MarkingTheNextStop_MovesItToTheHeadOfVisited_AndBack()
    {
        _service.Current = Route("Sol");
        using var vm = Create();
        var (notVisited, visited) = (vm.NotVisited, vm.Visited);
        var alpha = vm.NotVisited[0];

        vm.ToggleVisitedCommand.Execute(alpha);
        Assert.True(_service.Current!.IsVisited("Alpha Centauri"));
        Assert.Equal(new[] { "Sirius" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));
        // The same row, now the last visited; the next stop moved on
        Assert.Same(alpha, vm.Visited[0]);
        Assert.True(alpha is { IsVisited: true, IsLastVisited: true, IsNext: false, CanToggle: true });
        Assert.False(vm.Visited[1].CanToggle);
        Assert.True(vm.NotVisited[0].IsNext);

        // Marking it as not visited puts it back at the head of "Not visited"
        vm.ToggleVisitedCommand.Execute(alpha);
        Assert.Equal(new[] { "Alpha Centauri", "Sirius" }, Names(vm.NotVisited));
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

        // The journal ticks a stop
        _service.Set(Route("Sol"));

        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Reset }, changes);
        Assert.Same(rows[0], vm.Visited[0]);
        Assert.Equal(new[] { rows[1], rows[2] }, vm.NotVisited);

        changes.Clear();
        _service.Set(Route("Sol", "Alpha Centauri"));
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add }, changes);
        Assert.Equal(new[] { "Alpha Centauri", "Sol" }, Names(vm.Visited));

        // A new route builds new rows
        vm.Show(new Expedition("Other", ExpeditionKind.Route, "x", DateTime.UtcNow, [new ExpeditionStop("Achenar", 0, [])]));
        Assert.Equal("Achenar", Assert.Single(vm.NotVisited).System);
        Assert.Empty(vm.Visited);

        vm.Show(null);
        Assert.Empty(vm.NotVisited);
        Assert.Empty(vm.Visited);
        Assert.Equal((0, 0, false, false), (vm.NotVisitedCount, vm.VisitedCount, vm.HasNotVisited, vm.HasVisited));
        Assert.False(vm.HasRoute);
    }

    [Fact]
    public void SortByValue_SortsInsideEachGroup_NextStaysOnTheRoute()
    {
        // Values: Sol 2 M, Alpha Centauri 19.01 M, Sirius none
        _service.Current = Route();
        using var vm = Create();
        Assert.Equal(("VALUE", StopOrder.Route, false), (vm.ValueHeader, vm.Order, vm.IsSortedByValue));

        vm.SortByValueCommand.Execute(null);
        Assert.Equal(new[] { "Alpha Centauri", "Sol", "Sirius" }, Names(vm.NotVisited));
        Assert.Equal(("VALUE ↓", "Sort by value, lowest first", true), (vm.ValueHeader, vm.ValueHeaderTip, vm.IsSortedByValue));
        // Route numbers and the next stop don't move with the sort
        Assert.Equal(new[] { "2", "1", "3" }, vm.NotVisited.Select(r => r.Number));
        Assert.Equal("Sol", Assert.Single(vm.NotVisited, r => r.IsNext).System);

        vm.SortByValueCommand.Execute(null);
        Assert.Equal(new[] { "Sirius", "Sol", "Alpha Centauri" }, Names(vm.NotVisited));
        Assert.Equal("VALUE ↑", vm.ValueHeader);

        // Ticks keep the order of each group
        _service.Set(Route("Alpha Centauri", "Sol"));
        Assert.Equal(new[] { "Sirius" }, Names(vm.NotVisited));
        Assert.Equal(new[] { "Sol", "Alpha Centauri" }, Names(vm.Visited));
        Assert.True(vm.Visited[0].IsLastVisited);

        vm.SortByValueCommand.Execute(null);
        Assert.Equal(("VALUE", "Sort by value, highest first"), (vm.ValueHeader, vm.ValueHeaderTip));
        Assert.Equal(new[] { "Sol", "Alpha Centauri" }, Names(vm.Visited));
    }

    [Fact]
    public void Sorted_ANewRouteIsSortedToo_EqualValuesKeepTheirOrder()
    {
        _service.Current = Route();
        using var vm = Create();
        vm.SortByValueCommand.Execute(null);

        vm.Show(new Expedition("Other", ExpeditionKind.Route, "x", DateTime.UtcNow,
            [new ExpeditionStop("A", 0, []), new ExpeditionStop("B", 1, []), new ExpeditionStop("C", 1, [new ExpeditionBody("C 1", "Water world", 5)])]));
        Assert.Equal(new[] { "C", "A", "B" }, Names(vm.NotVisited));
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

        vm.ToggleVisitedCommand.Execute(vm.NotVisited[0]);
        Assert.True(_service.Current!.IsVisited("Sol"));
        Assert.True(vm.Visited[0].IsVisited);

        vm.ClearCommand.Execute(null);
        Assert.Null(_service.Current);
        Assert.Empty(vm.NotVisited);
        Assert.Empty(vm.Visited);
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
