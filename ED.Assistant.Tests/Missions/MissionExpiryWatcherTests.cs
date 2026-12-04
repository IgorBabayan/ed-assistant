using System.Text.Json;
using ED.Assistant.Application.Missions;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Missions;

namespace ED.Assistant.Tests.Missions;

/// <summary>One warning per mission, an hour before it expires; a timer, no polling.</summary>
public sealed class MissionExpiryWatcherTests : IDisposable
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private readonly List<(Mission Mission, TimeSpan Left)> _warned = [];
    private DateTime _now = MissionLogTests.Now;
    private readonly MissionExpiryWatcher _watcher;

    public MissionExpiryWatcherTests() => _watcher = new MissionExpiryWatcher((m, left) => _warned.Add((m, left)), () => _now);

    public void Dispose() => _watcher.Dispose();

    private static MissionLog Log(params (long Id, string Expiry)[] missions) => missions.Aggregate(MissionLog.Empty,
        (log, m) => log.Accept(JsonSerializer.Deserialize<MissionAcceptedEvent>(MissionLogTests.Accepted(m.Id, m.Expiry), Options)!));

    [Fact]
    public void MissionWithinTheHour_IsWarnedAtOnce_WithItsTimeLeft()
    {
        _watcher.OnMissions(Log((1, "2026-01-01T10:40:00Z")), isPlaying: true);

        var (mission, left) = Assert.Single(_warned);
        Assert.Equal(1, mission.Id);
        Assert.Equal(TimeSpan.FromMinutes(40), left);
    }

    [Fact]
    public void LaterMission_ArmsTheTimerForAnHourBefore()
    {
        _watcher.OnMissions(Log((1, "2026-01-01T15:00:00Z"), (2, "2026-01-01T13:00:00Z")), isPlaying: true);

        Assert.Empty(_warned);
        Assert.Equal(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), _watcher.NextCheck);

        _now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        _watcher.Check();

        Assert.Equal(2, Assert.Single(_warned).Mission.Id);
        Assert.Equal(new DateTime(2026, 1, 1, 14, 0, 0, DateTimeKind.Utc), _watcher.NextCheck);
    }

    [Fact]
    public void EachMission_IsWarnedOnce()
    {
        var log = Log((1, "2026-01-01T10:40:00Z"));
        _watcher.OnMissions(log, isPlaying: true);

        _now = _now.AddMinutes(10);
        _watcher.Check();
        // A new log (another mission accepted) still names it
        _watcher.OnMissions(log.Accept(JsonSerializer.Deserialize<MissionAcceptedEvent>(
            MissionLogTests.Accepted(5, "2026-01-03T10:00:00Z"), Options)!), isPlaying: true);

        Assert.Single(_warned);
    }

    [Fact]
    public void ExpiredMissions_AreNotWarned()
    {
        _watcher.OnMissions(Log((1, "2026-01-01T09:00:00Z")), isPlaying: true);

        Assert.Empty(_warned);
        Assert.Null(_watcher.NextCheck);
    }

    [Fact]
    public void NotPlaying_SaysNothing_UntilTheGameRuns()
    {
        var log = Log((1, "2026-01-01T10:40:00Z"));

        _watcher.OnMissions(log, isPlaying: false);
        Assert.Empty(_warned);
        Assert.Null(_watcher.NextCheck);

        _watcher.OnMissions(log, isPlaying: true);
        Assert.Single(_warned);
    }

    [Fact]
    public void Stop_DisarmsTheTimer()
    {
        _watcher.OnMissions(Log((1, "2026-01-01T15:00:00Z")), isPlaying: true);
        Assert.NotNull(_watcher.NextCheck);

        _watcher.Stop();

        Assert.Null(_watcher.NextCheck);
        _now = _now.AddHours(4.5);
        _watcher.Check();
        Assert.Empty(_warned);
    }

    [Fact]
    public void SameLog_IsNotCheckedAgain()
    {
        var log = Log((1, "2026-01-01T15:00:00Z"));
        _watcher.OnMissions(log, isPlaying: true);
        var armed = _watcher.NextCheck;

        _now = _now.AddHours(10);
        _watcher.OnMissions(log, isPlaying: true);

        Assert.Equal(armed, _watcher.NextCheck);
        Assert.Empty(_warned);
    }

    [Fact]
    public void ThrowingWarning_DoesNotStopTheOthers()
    {
        var said = new List<long>();
        using var watcher = new MissionExpiryWatcher((m, _) =>
        {
            said.Add(m.Id);
            throw new InvalidOperationException("voice down");
        }, () => _now);

        watcher.OnMissions(Log((1, "2026-01-01T10:40:00Z"), (2, "2026-01-01T10:50:00Z")), isPlaying: true);

        Assert.Equal(new long[] { 1, 2 }, said);
    }

    [Fact]
    public void Describe_SaysWhatWhenAndWhere()
    {
        var mission = new Mission(1, "Deliver 12 units of Gold", "", "Sol", "", null, 0);

        Assert.Equal("Deliver 12 units of Gold · 45 min left · Sol", MissionExpiryWatcher.Describe(mission, TimeSpan.FromMinutes(45)));
        Assert.Equal("Deliver 12 units of Gold · 1 min left", MissionExpiryWatcher.Describe(mission with { DestinationSystem = "" }, TimeSpan.FromSeconds(5)));
    }
}
