using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Types;
using ED.Assistant.Tests.Mining;
using ED.Assistant.Tests.Missions;
using ED.Assistant.Tests.Ships;

namespace ED.Assistant.Tests.State;

/// <summary>The journal lines behind the Ship, Missions and Mining pages, through the state applier.</summary>
public sealed class ShipMissionMiningStateTests
{
    private const string LoadGame =
        """{"timestamp":"2026-01-01T11:00:00Z","event":"LoadGame","Commander":"Jameson","Ship":"Krait_MkII","ShipName":"Night Owl","ShipIdent":"KR-02T","FuelLevel":32,"FuelCapacity":32,"Credits":1000}""";

    private static string Cargo(int limpets, bool listed = true) => listed
        ? $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Cargo","Vessel":"Ship","Count":{{limpets + 4}},"Inventory":[{"Name":"drones","Name_Localised":"Limpet","Count":{{limpets}},"Stolen":0},{"Name":"gold","Count":4,"Stolen":0}]}"""
        : $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Cargo","Vessel":"Ship","Count":{{limpets}}}""";

    private static string Launch(string type) =>
        $$"""{"timestamp":"2026-01-01T10:00:30Z","event":"LaunchDrone","Type":"{{type}}"}""";

    private const string Refined =
        """{"timestamp":"2026-01-01T10:03:00Z","event":"MiningRefined","Type":"$platinum_name;","Type_Localised":"Platinum"}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines) => await ApplyAsync(new JournalState(), lines);

    private static async Task<JournalState> ApplyAsync(JournalState state, params string[] lines)
    {
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task Loadout_SetsTheShip()
    {
        var state = await ApplyAsync(ShipTestLines.Loadout);

        Assert.Equal("Night Owl", state.Ship?.Name);
        Assert.Equal(10, state.Ship?.Modules.Count);
    }

    [Fact]
    public async Task Swap_MovesTheShipsAround()
    {
        var state = await ApplyAsync(ShipTestLines.Loadout, ShipTestLines.StoredShips, ShipTestLines.SwapToAsp);

        Assert.DoesNotContain(state.Fleet.Ships, s => s.ShipId == 3);
        Assert.Equal("Night Owl", state.Fleet.Ships.Single(s => s.ShipId == 12).Name);
    }

    [Fact]
    public async Task SoldShips_LeaveTheFleet()
    {
        var state = await ApplyAsync(ShipTestLines.StoredShips, ShipTestLines.SellAnaconda, ShipTestLines.SellOnRebuy);

        Assert.Empty(state.Fleet.Ships);
        Assert.True(state.Fleet.IsKnown);
    }

    [Fact]
    public async Task Missions_AreTracked_AndTheLoginListSetsThemStraight()
    {
        var state = await ApplyAsync(
            MissionLogTests.Accepted(1, "2026-01-02T10:00:00Z"),
            MissionLogTests.Accepted(2, "2026-01-02T12:00:00Z"),
            MissionLogTests.Redirected,
            MissionLogTests.Ended("MissionCompleted", 2, 4_000_000));

        Assert.Equal(1, state.Missions.Count);
        Assert.Equal(1, state.Missions.Completed);
        Assert.Equal(4_000_000, state.Missions.Earnings);

        await ApplyAsync(state, MissionLogTests.LoginList);

        Assert.Equal(new long[] { 9, 1 }, state.Missions.Missions.Select(m => m.Id));
    }

    [Fact]
    public async Task MissionCompleted_StillCountsTheMaterialRewards()
    {
        var state = await ApplyAsync(
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Materials","Raw":[{"Name":"iron","Count":10}],"Manufactured":[],"Encoded":[]}""",
            """{"timestamp":"2026-01-01T10:30:00Z","event":"MissionCompleted","MissionID":1,"Reward":100,"MaterialsReward":[{"Name":"iron","Category":"Raw","Count":3}]}""");

        Assert.Equal(13, state.Inventory["iron"]);
        Assert.Equal(1, state.Missions.Completed);
    }

    [Fact]
    public async Task Prospects_AreCounted_AndTheGoodOnesAnnounced()
    {
        var state = await ApplyAsync(MiningStatsTests.Platinum, MiningStatsTests.Dull, MiningStatsTests.Motherlode);

        Assert.Equal(3, state.Mining.Prospected);
        var alerts = state.PendingAnnouncements.OfType<ProspectAlert>().ToArray();
        Assert.Equal(2, alerts.Length);
        Assert.Equal("Platinum", alerts[0].Prospect.BestValuable?.Name);
        Assert.True(alerts[1].Prospect.HasMotherlode);
    }

    [Fact]
    public async Task Limpets_FromTheListedHold_ThenLaunchesAndPurchases()
    {
        var state = await ApplyAsync(
            Cargo(20),
            Launch("Prospector"),
            Launch("Collection"),
            """{"timestamp":"2026-01-01T10:01:00Z","event":"BuyDrones","Type":"Drones","Count":5,"BuyPrice":101,"TotalCost":505}""",
            """{"timestamp":"2026-01-01T10:02:00Z","event":"EjectCargo","Type":"drones","Count":2,"Abandoned":true}""",
            // A later Cargo line only has the total: the count stays as followed
            Cargo(50, listed: false),
            Refined);

        Assert.Equal(21, state.Mining.Limpets);
        Assert.Equal(1, state.Mining.ProspectorsLaunched);
        Assert.Equal(1, state.Mining.CollectorsLaunched);
        Assert.Equal(1, state.Mining.RefinedTotal);
        Assert.Equal(1, state.Mining.Refined["Platinum"]);
    }

    [Fact]
    public async Task SrvCargo_IsNotTheShipsHold()
    {
        var state = await ApplyAsync(
            Cargo(20),
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Cargo","Vessel":"SRV","Count":0,"Inventory":[]}""");

        Assert.Equal(20, state.Mining.Limpets);
    }

    [Fact]
    public async Task Login_StartsTheSessionCountersAgain()
    {
        var state = await ApplyAsync(
            Cargo(10),
            MiningStatsTests.Platinum,
            Refined,
            MissionLogTests.Accepted(1, "2026-01-02T10:00:00Z"),
            MissionLogTests.Ended("MissionCompleted", 7, 500),
            LoadGame);

        Assert.False(state.Mining.HasActivity);
        Assert.Equal(10, state.Mining.Limpets);
        Assert.Equal(0, state.Missions.Completed);
        Assert.Equal(1, state.Missions.Count);
    }

    [Fact]
    public async Task NewEvents_DontCrowdTheRecentEvents()
    {
        var state = await ApplyAsync(ShipTestLines.Loadout, ShipTestLines.StoredShips, MissionLogTests.LoginList,
            MiningStatsTests.Platinum, Refined, Launch("Prospector"), Cargo(3));

        Assert.Empty(state.RecentEvents);
    }

    [Fact]
    public async Task Snapshot_SharesTheImmutableParts()
    {
        var state = await ApplyAsync(ShipTestLines.Loadout, ShipTestLines.StoredShips, MissionLogTests.LoginList, MiningStatsTests.Platinum);

        var copy = state.CreateSnapshot();

        Assert.Same(state.Ship, copy.Ship);
        Assert.Same(state.Fleet, copy.Fleet);
        Assert.Same(state.Missions, copy.Missions);
        Assert.Same(state.Mining, copy.Mining);
    }

    [Fact]
    public async Task OtherLines_KeepTheSameReferences()
    {
        var state = await ApplyAsync(ShipTestLines.Loadout, MissionLogTests.LoginList, MiningStatsTests.Platinum);
        var (ship, missions, mining) = (state.Ship, state.Missions, state.Mining);

        await ApplyAsync(state, """{"timestamp":"2026-01-01T10:00:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"JumpDist":7.5}""");

        Assert.Same(ship, state.Ship);
        Assert.Same(missions, state.Missions);
        Assert.Same(mining, state.Mining);
    }
}
