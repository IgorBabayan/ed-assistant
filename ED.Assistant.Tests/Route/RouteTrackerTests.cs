using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Route;
using ED.Assistant.Domain.Status;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Route;

/// <summary>Position on the plotted route, jumps left, and whether the fuel reaches a scoopable star.</summary>
public sealed class RouteTrackerTests
{
    private sealed class FakeRoutes : INavRouteWatchService
    {
        public IReadOnlyList<NavRouteEntry> Current { get; private set; } = [];
        public event EventHandler<IReadOnlyList<NavRouteEntry>>? RouteChanged;
        public int Subscribers => RouteChanged?.GetInvocationList().Length ?? 0;

        public void Publish(IReadOnlyList<NavRouteEntry> route)
        {
            Current = route;
            RouteChanged?.Invoke(this, route);
        }

        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class FakeStatus : IStatusWatchService
    {
        public GameStatus? Current { get; private set; }
        public event EventHandler<GameStatus>? StatusChanged;
        public int Subscribers => StatusChanged?.GetInvocationList().Length ?? 0;

        public void Fuel(double? tonnes)
        {
            Current = new GameStatus(DateTimeOffset.UtcNow, 0, 0, null, null, null, null, tonnes);
            StatusChanged?.Invoke(this, Current.Value);
        }

        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class RecordingSpeech : ISpeechService
    {
        public List<string> Said { get; } = [];
        public bool IsEnabled => true;
        public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Said.Add(text);
        public void StopAll() { }
    }

    // A route along the x axis, 10 ly per jump; star classes pick where fuel can be scooped
    private static IReadOnlyList<NavRouteEntry> Route(params string[] starClasses) =>
        starClasses.Select((starClass, i) => new NavRouteEntry($"System {i}", 100 + i, starClass, i * 10, 0, 0)).ToArray();

    private static long Address(int index) => 100 + index;

    private static FSDJumpEvent Jump(int index, double fuelUsed, int minute) => new()
    {
        Timestamp = new DateTime(2026, 12, 4, 6, minute, 0, DateTimeKind.Utc),
        StarSystem = $"System {index}",
        SystemAddress = Address(index),
        FuelUsed = fuelUsed
    };

    private readonly FakeRoutes _routes = new();
    private readonly FakeStatus _status = new();
    private readonly RecordingSpeech _speech = new();
    private readonly List<RouteProgress?> _published = [];

    private RouteTracker Create()
    {
        var tracker = new RouteTracker(_routes, _status, new VoiceAnnouncer(_speech, () => new VoiceSettings()));
        tracker.ProgressChanged += (_, p) => _published.Add(p);
        return tracker;
    }

    [Fact]
    public void PlottedRoute_FromTheCurrentSystem()
    {
        using var tracker = Create();
        tracker.OnJournal(Address(0), null);

        _routes.Publish(Route("G", "K", "N", "M", "DA"));

        var progress = Assert.Single(_published)!;
        Assert.Equal("System 4", progress.Destination.StarSystem);
        Assert.Equal(4, progress.JumpsLeft);
        Assert.Equal(40, progress.DistanceLeft, 6);
        Assert.Equal(new[] { "System 1", "System 2", "System 3" }, progress.Upcoming.Select(e => e.StarSystem));
        Assert.Equal(1, progress.JumpsToScoopable);
        // No jump seen yet: fuel use unknown, so no warning
        Assert.Null(progress.FuelJumps);
        Assert.False(progress.IsFuelLow);
    }

    [Fact]
    public void Jumping_MovesAlong_AndTheDestinationEndsIt()
    {
        using var tracker = Create();
        _routes.Publish(Route("G", "N", "K", "M"));

        tracker.OnJournal(Address(1), Jump(1, 2, 1));
        Assert.Equal(2, tracker.Current!.JumpsLeft);
        Assert.Equal(20, tracker.Current.DistanceLeft, 6);
        Assert.Equal(1, tracker.Current.JumpsToScoopable);

        tracker.OnJournal(Address(2), Jump(2, 2, 2));
        Assert.Equal(new[] { "System 3" }, tracker.Current!.Upcoming.Select(e => e.StarSystem));

        tracker.OnJournal(Address(3), Jump(3, 2, 3));
        Assert.Null(tracker.Current);
        Assert.Null(_published[^1]);
    }

    [Fact]
    public void SameJournalState_PublishesNothing()
    {
        using var tracker = Create();
        _routes.Publish(Route("G", "K", "M"));
        var jump = Jump(1, 2, 1);
        tracker.OnJournal(Address(1), jump);
        _published.Clear();

        // Every journal batch passes the same current system and last jump
        tracker.OnJournal(Address(1), jump);
        tracker.OnJournal(Address(1), jump);

        Assert.Empty(_published);
    }

    [Fact]
    public void OffTheRoute_CountsFromWhereItWasPlotted()
    {
        using var tracker = Create();
        tracker.OnJournal(999, null);

        _routes.Publish(Route("G", "K", "M"));

        Assert.Equal(2, tracker.Current!.JumpsLeft);
    }

    [Fact]
    public void FuelJumps_UseTheHighestRecentFuelUse()
    {
        using var tracker = Create();
        _routes.Publish(Route("G", "L", "L", "L", "L", "L", "L", "L", "L", "K"));
        _status.Fuel(10);

        tracker.OnJournal(Address(1), Jump(1, 1.0, 1));
        Assert.Equal(10, tracker.Current!.FuelJumps);

        tracker.OnJournal(Address(2), Jump(2, 2.5, 2));
        Assert.Equal(4, tracker.Current!.FuelJumps);

        // A smaller jump doesn't lower the cautious estimate while 2.5 t is in the window
        tracker.OnJournal(Address(3), Jump(3, 0.5, 3));
        Assert.Equal(4, tracker.Current!.FuelJumps);

        // Five more jumps push the 2.5 t out of the window
        for (var i = 4; i <= 8; i++)
            tracker.OnJournal(Address(i), Jump(i, 1.0, i));
        Assert.Equal(10, tracker.Current!.FuelJumps);
    }

    [Fact]
    public void TaxiAndMulticrewJumps_TeachNothing()
    {
        using var tracker = Create();
        _routes.Publish(Route("G", "K", "M"));
        _status.Fuel(10);

        tracker.OnJournal(Address(1), Jump(1, 0, 1));

        Assert.Null(tracker.Current!.FuelJumps);
    }

    [Fact]
    public void FuelBurn_PublishesOnlyWholeJumps()
    {
        using var tracker = Create();
        _routes.Publish(Route("G", "L", "L", "L", "L", "K"));
        _status.Fuel(9.95);
        tracker.OnJournal(Address(1), Jump(1, 2, 1));
        Assert.Equal(4, tracker.Current!.FuelJumps);
        _published.Clear();

        _status.Fuel(9.9);   // still 4 whole jumps of 2 t
        _status.Fuel(9.5);
        _status.Fuel(8.1);
        _status.Fuel(7.9);   // 3 jumps
        _status.Fuel(null);  // on foot: kept
        _status.Fuel(7.8);   // still 3

        Assert.Equal(new int?[] { 3 }, _published.Select(p => p!.FuelJumps));
    }

    [Fact]
    public void LowFuel_IsSaidOnce_UntilItRecovers()
    {
        using var tracker = Create();
        // Next scoopable star 4 jumps away
        _routes.Publish(Route("G", "L", "N", "DA", "K", "M"));
        _status.Fuel(10);
        tracker.OnJournal(Address(0), Jump(0, 2, 1));
        Assert.False(tracker.Current!.IsFuelLow);

        _status.Fuel(7.5);   // 3 jumps of fuel, scoopable in 4
        Assert.True(tracker.Current!.IsFuelLow);
        _status.Fuel(5.5);   // 2 jumps: still low, not said again
        Assert.Equal(2, tracker.Current!.FuelJumps);
        Assert.Equal(new[] { "Low fuel. Enough for 3 jumps, next scoopable star in 4 jumps." }, _speech.Said);

        _status.Fuel(16);    // refuelled
        Assert.False(tracker.Current!.IsFuelLow);
        _status.Fuel(6);     // low again: said again
        Assert.Equal(2, _speech.Said.Count);
    }

    [Fact]
    public void NoScoopableAhead_WarnsWhenTheFuelMissesTheDestination()
    {
        using var tracker = Create();
        _routes.Publish(Route("K", "L", "L", "N"));
        _status.Fuel(12);
        tracker.OnJournal(Address(0), Jump(0, 4, 1));

        Assert.Null(tracker.Current!.JumpsToScoopable);
        Assert.False(tracker.Current.IsFuelLow);   // 3 jumps of fuel, 3 jumps left
        _status.Fuel(11);
        Assert.True(tracker.Current!.IsFuelLow);   // 2 jumps of fuel
    }

    [Fact]
    public void NewRoute_StartsOver_AndClearingItHidesIt()
    {
        using var tracker = Create();
        tracker.OnJournal(Address(0), null);
        _routes.Publish(Route("G", "K", "M"));

        _routes.Publish(Route("G", "K", "M", "F", "A"));
        Assert.Equal(4, tracker.Current!.JumpsLeft);

        _routes.Publish([]);
        Assert.Null(tracker.Current);
        Assert.Null(_published[^1]);
    }

    [Fact]
    public void StartsFromTheWatchers_AndUnsubscribesOnDispose()
    {
        _routes.Publish(Route("G", "K", "M"));
        _status.Fuel(10);
        var tracker = Create();

        Assert.Equal(2, tracker.Current!.JumpsLeft);
        Assert.Equal((1, 1), (_routes.Subscribers, _status.Subscribers));

        tracker.Dispose();
        Assert.Equal((0, 0), (_routes.Subscribers, _status.Subscribers));
    }
}
