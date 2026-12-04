using ED.Assistant.Application.Safety;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Tests.Safety;

/// <summary>Warnings when a danger flag turns on in the live status: once, not while it stays on.</summary>
public sealed class ShipSafetyMonitorTests : IDisposable
{
    private sealed class FakeStatus : IStatusWatchService
    {
        public GameStatus? Current { get; set; }
        public event EventHandler<GameStatus>? StatusChanged;
        public int Listeners => StatusChanged?.GetInvocationList().Length ?? 0;
        public void Publish(GameStatus status) => StatusChanged?.Invoke(this, status);
        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private static readonly DateTimeOffset Start = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
    private const uint Ship = GameStatus.InMainShipFlag;

    private readonly FakeStatus _status = new();
    private readonly List<SafetyWarning> _said = [];
    private bool _hasRoute;
    private readonly ShipSafetyMonitor _monitor;

    public ShipSafetyMonitorTests() => _monitor = new ShipSafetyMonitor(_status, _said.Add, () => _hasRoute);

    public void Dispose() => _monitor.Dispose();

    private void Publish(uint flags, double seconds = 0) =>
        _status.Publish(new GameStatus(Start.AddSeconds(seconds), flags, 0, null, null, null, null));

    [Fact]
    public void FirstStatus_IsOnlyTheBaseline()
    {
        Publish(Ship | GameStatus.OverheatingFlag);

        Assert.Empty(_said);
    }

    [Fact]
    public void FlagTurningOn_IsSaidOnce_NotWhileItStaysOn()
    {
        Publish(Ship);
        Publish(Ship | GameStatus.OverheatingFlag, 1);
        Publish(Ship | GameStatus.OverheatingFlag | GameStatus.HasLatLongFlag, 2);

        Assert.Equal(new[] { SafetyWarning.Overheating }, _said);
    }

    [Fact]
    public void SameWarning_WaitsForTheCooldown()
    {
        Publish(Ship);
        Publish(Ship | GameStatus.OverheatingFlag, 1);
        Publish(Ship, 10);
        Publish(Ship | GameStatus.OverheatingFlag, 20);
        Publish(Ship, 70);
        Publish(Ship | GameStatus.OverheatingFlag, 62 + ShipSafetyMonitor.Cooldown.TotalSeconds);

        Assert.Equal(new[] { SafetyWarning.Overheating, SafetyWarning.Overheating }, _said);
    }

    [Fact]
    public void InterdictionAndLowFuel_AreSaid()
    {
        Publish(Ship);
        Publish(Ship | GameStatus.BeingInterdictedFlag | GameStatus.LowFuelFlag, 1);

        Assert.Equal(new[] { SafetyWarning.Interdiction, SafetyWarning.LowFuel }, _said);
    }

    [Fact]
    public void LowFuel_OnARoute_IsLeftToTheRouteTracker()
    {
        _hasRoute = true;
        Publish(Ship);
        Publish(Ship | GameStatus.LowFuelFlag, 1);

        Assert.Empty(_said);
    }

    [Fact]
    public void OutsideTheShip_NothingIsSaid()
    {
        Publish(0);
        Publish(GameStatus.OverheatingFlag, 1);

        Assert.Empty(_said);
    }

    [Fact]
    public void StatusAlreadyKnown_IsTheBaseline()
    {
        var status = new FakeStatus { Current = new GameStatus(Start, Ship | GameStatus.OverheatingFlag, 0, null, null, null, null) };
        var said = new List<SafetyWarning>();
        using var monitor = new ShipSafetyMonitor(status, said.Add);

        status.Publish(new GameStatus(Start.AddSeconds(1), Ship | GameStatus.OverheatingFlag, 0, null, null, null, null));

        Assert.Empty(said);
    }

    [Fact]
    public void FailingVoice_DoesNotStopTheOtherWarnings()
    {
        var said = new List<SafetyWarning>();
        using var monitor = new ShipSafetyMonitor(_status, w =>
        {
            said.Add(w);
            throw new InvalidOperationException("voice down");
        });

        Publish(Ship);
        Publish(Ship | GameStatus.OverheatingFlag | GameStatus.BeingInterdictedFlag, 1);

        Assert.Equal(new[] { SafetyWarning.Overheating, SafetyWarning.Interdiction }, said);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        Assert.Equal(1, _status.Listeners);

        _monitor.Dispose();

        Assert.Equal(0, _status.Listeners);
    }

    [Fact]
    public void Flags_AreReadFromStatus()
    {
        var status = new GameStatus(Start, Ship | GameStatus.LowFuelFlag | GameStatus.OverheatingFlag | GameStatus.BeingInterdictedFlag,
            0, null, null, null, null);

        Assert.True(status.IsInMainShip);
        Assert.True(status.IsLowFuel);
        Assert.True(status.IsOverheating);
        Assert.True(status.IsBeingInterdicted);
        Assert.False(default(GameStatus).IsOverheating);
    }
}
