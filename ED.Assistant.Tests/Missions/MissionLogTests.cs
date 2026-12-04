using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Missions;

namespace ED.Assistant.Tests.Missions;

public sealed class MissionLogTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    internal static readonly DateTime Now = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    internal static string Accepted(long id, string expiry, string name = "Deliver 12 units of Gold", long reward = 1_200_000,
        string system = "Sol", string station = "Abraham Lincoln") =>
        $$"""{"timestamp":"2026-01-01T09:00:00Z","event":"MissionAccepted","Faction":"Mother Gaia","Name":"Mission_Delivery","LocalisedName":"{{name}}","Commodity":"$Gold_Name;","Commodity_Localised":"Gold","Count":12,"DestinationSystem":"{{system}}","DestinationStation":"{{station}}","Expiry":"{{expiry}}","Wing":false,"Influence":"++","Reputation":"++","Reward":{{reward}},"MissionID":{{id}}}""";

    internal static string Ended(string eventName, long id, long reward = 0) =>
        $$"""{"timestamp":"2026-01-01T10:30:00Z","event":"{{eventName}}","Faction":"Mother Gaia","Name":"Mission_Delivery_name","MissionID":{{id}},"Reward":{{reward}}}""";

    internal const string Redirected =
        """{"timestamp":"2026-01-01T10:20:00Z","event":"MissionRedirected","MissionID":2,"Name":"Mission_Massacre","NewDestinationStation":"Daedalus","NewDestinationSystem":"Sol","OldDestinationStation":"","OldDestinationSystem":"Lave"}""";

    internal const string LoginList =
        """{"timestamp":"2026-01-01T10:00:00Z","event":"Missions","Active":[{"MissionID":1,"Name":"Mission_Delivery_name","PassengerMission":false,"Expires":7200},{"MissionID":9,"Name":"Mission_Courier_Boom_name","PassengerMission":false,"Expires":1800}],"Failed":[],"Complete":[]}""";

    private static T Read<T>(string line) => JsonSerializer.Deserialize<T>(line, Options)!;

    private static MissionLog Two() => MissionLog.Empty
        .Accept(Read<MissionAcceptedEvent>(Accepted(1, "2026-01-02T10:00:00Z")))
        .Accept(Read<MissionAcceptedEvent>(Accepted(2, "2026-01-01T12:00:00Z", "Kill 12 pirates", 4_000_000, "Lave", "")));

    [Fact]
    public void Accept_ReadsTheMission_SoonestExpiryFirst()
    {
        var log = Two();

        Assert.Equal(new long[] { 2, 1 }, log.Missions.Select(m => m.Id));
        var gold = log.Missions.Single(m => m.Id == 1);
        Assert.Equal("Deliver 12 units of Gold", gold.Name);
        Assert.Equal("Mother Gaia", gold.Faction);
        Assert.Equal("Sol / Abraham Lincoln", gold.Destination);
        Assert.Equal(1_200_000, gold.Reward);
        Assert.Equal(new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc), gold.Expiry);
        Assert.Equal(5_200_000, log.TotalReward);
        Assert.Equal("Lave", log.Missions[0].Destination);
    }

    [Fact]
    public void Accept_SameIdTwice_KeepsOne()
    {
        var log = Two().Accept(Read<MissionAcceptedEvent>(Accepted(1, "2026-01-02T10:00:00Z")));

        Assert.Equal(2, log.Count);
    }

    [Fact]
    public void Completed_RemovesIt_AndCountsTheReward()
    {
        var log = Two().End(Read<MissionEndedEvent>(Ended("MissionCompleted", 1, 1_250_000)));

        Assert.Equal(new long[] { 2 }, log.Missions.Select(m => m.Id));
        Assert.Equal(1, log.Completed);
        Assert.Equal(1_250_000, log.Earnings);
    }

    [Theory]
    [InlineData("MissionFailed")]
    [InlineData("MissionAbandoned")]
    public void FailedOrAbandoned_OnlyRemovesIt(string eventName)
    {
        var log = Two().End(Read<MissionEndedEvent>(Ended(eventName, 1)));

        Assert.Equal(1, log.Count);
        Assert.Equal(0, log.Completed);
        Assert.Equal(0, log.Earnings);
    }

    [Fact]
    public void Failed_UnknownMission_ChangesNothing()
    {
        var log = Two();

        Assert.Same(log, log.End(Read<MissionEndedEvent>(Ended("MissionFailed", 99))));
    }

    [Fact]
    public void Redirect_ChangesTheDestination_AndMarksItForHandIn()
    {
        var mission = Two().Redirect(Read<MissionRedirectedEvent>(Redirected)).Missions.Single(m => m.Id == 2);

        Assert.True(mission.IsRedirected);
        Assert.Equal("Sol / Daedalus", mission.Destination);
    }

    [Fact]
    public void Reconcile_KeepsKnownDetails_DropsMissionsNotListed_AndAddsUnknownOnes()
    {
        var log = Two().Reconcile(Read<MissionsEvent>(LoginList));

        Assert.Equal(new long[] { 9, 1 }, log.Missions.Select(m => m.Id));
        Assert.Equal("Deliver 12 units of Gold", log.Missions.Single(m => m.Id == 1).Name);
        var courier = log.Missions.Single(m => m.Id == 9);
        Assert.Equal("Courier", courier.Name);
        Assert.Equal(Now.AddMinutes(30), courier.Expiry);
    }

    [Fact]
    public void NextToExpire_SkipsExpiredOnes()
    {
        var log = Two();

        Assert.Equal(2, log.NextToExpire(Now)?.Id);
        Assert.Equal(1, log.NextToExpire(Now.AddHours(3))?.Id);
        Assert.Null(log.NextToExpire(Now.AddDays(2)));
    }

    [Fact]
    public void TimeLeft_IsZeroOnceExpired_AndNullWithoutExpiry()
    {
        var mission = new Mission(1, "M", "", "", "", Now.AddMinutes(30), 0);

        Assert.Equal(TimeSpan.FromMinutes(30), mission.TimeLeft(Now));
        Assert.Equal(TimeSpan.Zero, mission.TimeLeft(Now.AddHours(1)));
        Assert.True(mission.IsExpired(Now.AddHours(1)));
        Assert.Null((mission with { Expiry = null }).TimeLeft(Now));
    }

    [Fact]
    public void ResetCounters_KeepsTheMissions()
    {
        var log = Two().End(Read<MissionEndedEvent>(Ended("MissionCompleted", 1, 5)));

        var reset = log.ResetCounters();

        Assert.Equal(0, reset.Completed);
        Assert.Equal(0, reset.Earnings);
        Assert.Equal(1, reset.Count);
        Assert.Same(MissionLog.Empty, MissionLog.Empty.ResetCounters());
    }

    [Theory]
    [InlineData("Mission_Courier_Boom_name", "Courier")]
    [InlineData("Mission_Delivery_Wing_name", "Delivery")]
    [InlineData("Mission_PassengerVIP_name", "Passengervip")]
    [InlineData("Mission_Massacre_Conflict_CivilWar_name", "Massacre Conflict")]
    [InlineData(null, "Mission")]
    public void ReadableSymbol(string? symbol, string name) => Assert.Equal(name, MissionLog.ReadableSymbol(symbol));
}
