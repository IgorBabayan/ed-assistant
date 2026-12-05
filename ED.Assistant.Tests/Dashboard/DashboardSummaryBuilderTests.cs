using ED.Assistant.Domain.DTO;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

public class DashboardSummaryBuilderTests
{
    private static readonly DateTime Utc = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private static JournalState Sol() => new()
    {
        Commander = new CommanderEvent { Timestamp = Utc, Name = "Omega" },
        LoadGame = new LoadGameEvent
        {
            Timestamp = Utc.AddMinutes(-10), Ship = "Anaconda", ShipName = "Explorer", ShipIdent = "ED-01",
            FuelLevel = 32, FuelCapacity = 32, Credits = 1_284_357_890
        },
        FSDJump = new FSDJumpEvent
        {
            Timestamp = Utc, StarSystem = "Sol", SystemAddress = 10477373803, Security = "High Security",
            Government = "Democracy", Economy = "High Tech", Allegiance = "Federation", Population = 22_780_871,
            JumpDist = 12.5, FuelUsed = 1.5, FuelLevel = 32
        }
    };

    [Fact]
    public void Build_FormatsTheDesignValues()
    {
        var summary = DashboardSummaryBuilder.Build(Sol());

        Assert.Equal("Omega", summary.CommanderName);
        Assert.Equal("Anaconda", summary.Ship);
        Assert.Equal("Explorer - ED-01", summary.ShipName);
        Assert.Equal("1,284,357,890 Cr", summary.Credits);
        Assert.Equal("Sol", summary.SystemName);
        Assert.Equal("High Security  ·  Democracy", summary.SystemDetails);
        Assert.True(summary.HasSystemDetails);
        Assert.Equal("High Tech", summary.Economy);
        Assert.Equal("Federation", summary.Allegiance);
        Assert.Equal("22,780,871", summary.Population);
        Assert.Equal("Population: 22,780,871", summary.PopulationLine);
        Assert.Equal("12.50 ly", summary.JumpDistance);
        Assert.Equal("1.50 t", summary.FuelUsed);
        Assert.Equal("100%", summary.FuelLevel);
        Assert.Equal(4, summary.FuelSegments);
        Assert.True(summary.IsFuelSegment4Lit);
    }

    [Fact]
    public void Build_EmptyState_ShowsPlaceholders()
    {
        var summary = DashboardSummaryBuilder.Build(new JournalState());

        Assert.Equal(DashboardSummary.DefaultCommander, summary.CommanderName);
        Assert.Equal(DashboardSummary.Missing, summary.Ship);
        Assert.Equal(DashboardSummary.Missing, summary.ShipName);
        Assert.Equal(DashboardSummary.Missing, summary.Credits);
        Assert.Equal(DashboardSummary.Missing, summary.SystemName);
        Assert.Equal(DashboardSummary.Missing, summary.Population);
        Assert.Equal(DashboardSummary.Missing, summary.FuelLevel);
        Assert.Equal(string.Empty, summary.SystemDetails);
        Assert.False(summary.HasSystemDetails);
        Assert.Equal(0, summary.FuelSegments);
        Assert.False(summary.IsFuelSegment1Lit);
    }

    [Fact]
    public void Build_ShipWithoutName_ShowsItsIdent()
    {
        var state = Sol();
        state.LoadGame!.ShipName = " ";

        Assert.Equal("ED-01", DashboardSummaryBuilder.Build(state).ShipName);
    }

    [Fact]
    public void Build_ShipWithoutIdent_ShowsItsName()
    {
        var state = Sol();
        state.LoadGame!.ShipIdent = "";

        Assert.Equal("Explorer", DashboardSummaryBuilder.Build(state).ShipName);
    }

    [Fact]
    public void Build_ShipType_IsTheGamesName_NotTheJournalSymbol()
    {
        var state = Sol();
        state.LoadGame!.Ship = "Explorer_NX";
        state.LoadGame.ShipName = "Enterprise";
        state.LoadGame.ShipIdent = "SR-2";

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal(("Caspian Explorer", "Enterprise - SR-2"), (summary.Ship, summary.ShipName));
    }

    [Fact]
    public void Build_LocalisedShipName_Wins()
    {
        var state = Sol();
        state.LoadGame!.Ship = "ExplorationSuit_Class5";
        state.LoadGame.ShipLocalised = "Artemis Suit";

        Assert.Equal("Artemis Suit", DashboardSummaryBuilder.Build(state).Ship);
    }

    [Fact]
    public void Build_NewerLoadout_IsTheShipFlown()
    {
        // A ship swap after login writes a Loadout, not a LoadGame
        var state = Sol();
        state.Ship = ShipLoadout.From(new LoadoutEvent
        {
            Timestamp = Utc, Ship = "explorer_nx", ShipName = " Enterprise ", ShipIdent = "SR-2"
        });

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal(("Caspian Explorer", "Enterprise - SR-2"), (summary.Ship, summary.ShipName));
    }

    [Fact]
    public void Build_OlderLoadout_GivesWayToANewerLoadGame()
    {
        var state = Sol();
        state.Ship = ShipLoadout.From(new LoadoutEvent { Timestamp = Utc.AddHours(-1), Ship = "sidewinder", ShipName = "Old" });

        Assert.Equal(("Anaconda", "Explorer - ED-01"), (DashboardSummaryBuilder.Build(state).Ship, DashboardSummaryBuilder.Build(state).ShipName));
    }

    [Theory]
    [InlineData(32, 100, 4)]
    [InlineData(20, 63, 3)]
    [InlineData(16, 50, 2)]
    [InlineData(0.5, 2, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(40, 100, 4)] // more than the tank holds (e.g. after a refit) is clamped
    public void Build_FuelGauge(double level, int percent, int segments)
    {
        var state = Sol();
        state.FSDJump!.FuelLevel = level;

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal($"{percent}%", summary.FuelLevel);
        Assert.Equal(segments, summary.FuelSegments);
        Assert.Equal(segments >= 1, summary.IsFuelSegment1Lit);
        Assert.Equal(segments >= 2, summary.IsFuelSegment2Lit);
        Assert.Equal(segments >= 3, summary.IsFuelSegment3Lit);
        Assert.Equal(segments >= 4, summary.IsFuelSegment4Lit);
    }

    [Fact]
    public void Build_FuelComesFromTheNewestEvent()
    {
        var state = Sol();
        state.LoadGame!.Timestamp = Utc.AddMinutes(5);
        state.LoadGame.FuelLevel = 8;

        Assert.Equal("25%", DashboardSummaryBuilder.Build(state).FuelLevel);
    }

    [Fact]
    public void Build_UnknownTankSize_HidesTheFuelLevel()
    {
        var state = Sol();
        state.LoadGame!.FuelCapacity = 0;

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal(DashboardSummary.Missing, summary.FuelLevel);
        Assert.Equal(0, summary.FuelSegments);
    }

    [Fact]
    public void Build_NewerLocationInAnotherSystem_ShowsItsNameWithoutStaleDetails()
    {
        var state = Sol();
        state.Location = new LocationEvent { Timestamp = Utc.AddMinutes(1), StarSystem = "Achenar", SystemAddress = 1 };

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal("Achenar", summary.SystemName);
        Assert.Equal(DashboardSummary.Missing, summary.Economy);
        Assert.Equal(DashboardSummary.Missing, summary.Population);
        Assert.Equal(string.Empty, summary.SystemDetails);
    }

    [Fact]
    public void Build_LocationInTheJumpSystem_KeepsTheDetails()
    {
        var state = Sol();
        state.Location = new LocationEvent { Timestamp = Utc.AddMinutes(1), StarSystem = "Sol", SystemAddress = 10477373803 };

        var summary = DashboardSummaryBuilder.Build(state);

        Assert.Equal("Sol", summary.SystemName);
        Assert.Equal("High Tech", summary.Economy);
    }

    [Fact]
    public void TopRank_PicksTheRankClosestToItsMaximum()
    {
        var ranks = new[]
        {
            new RankDTO { Name = "Combat", Level = "Expert", Value = 5, Maximum = 8 },
            new RankDTO { Name = "Explore", Level = "Elite", Value = 8, Maximum = 8 },
            new RankDTO { Name = "Empire", Level = "King", Value = 14, Maximum = 14 }
        };

        // Explore and Empire are both at 100%: the first one wins
        Assert.Equal("Elite", DashboardSummaryBuilder.TopRank(ranks));
    }

    [Fact]
    public void TopRank_WithoutRanks_IsMissing()
    {
        Assert.Equal(DashboardSummary.Missing, DashboardSummaryBuilder.TopRank(null));
        Assert.Equal(DashboardSummary.Missing, DashboardSummaryBuilder.TopRank([]));
        Assert.Equal(DashboardSummary.Missing,
            DashboardSummaryBuilder.TopRank([new RankDTO { Level = "Harmless", Value = 0, Maximum = 0 }]));
    }
}
