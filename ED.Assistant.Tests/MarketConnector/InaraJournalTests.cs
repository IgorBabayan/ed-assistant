using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Inara;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>Journal lines into Inara API events, as EDMC's Inara plugin sends them.</summary>
public sealed class InaraJournalTests
{
    internal const string At = "2026-12-04T14:00:00Z";

    internal static string Fileheader(string version = "4.2.0.100") =>
        $$"""{"timestamp":"{{At}}","event":"Fileheader","part":1,"gameversion":"{{version}}","build":"r1 "}""";

    internal static string LoadGame(string commander = "Jameson", string ship = "Anaconda") =>
        $$"""{"timestamp":"{{At}}","event":"LoadGame","Commander":"{{commander}}","Ship":"{{ship}}","ShipID":7,"ShipName":"Lucky","ShipIdent":"JM-01","Credits":12345678,"Loan":0,"gameversion":"4.2.0.100"}""";

    internal static string FsdJump(string system = "Sol", string extra = "") =>
        $$"""{"timestamp":"{{At}}","event":"FSDJump","StarSystem":"{{system}}","SystemAddress":10477373803,"StarPos":[0.0,0.0,0.0],"JumpDist":8.53{{extra}}}""";

    internal static string Docked(string station = "Abraham Lincoln") =>
        $$"""{"timestamp":"{{At}}","event":"Docked","StationName":"{{station}}","StarSystem":"Sol","SystemAddress":10477373803,"MarketID":128016640}""";

    private static IReadOnlyList<InaraEvent> Apply(InaraJournal journal, string line, bool wanted = true) =>
        journal.Apply((string)JsonNode.Parse(line)!["event"]!, line, wanted);

    private static InaraJournal Playing(params string[] lines)
    {
        var journal = new InaraJournal();
        foreach (var line in new[] { Fileheader(), LoadGame() }.Concat(lines))
            Apply(journal, line);
        return journal;
    }

    [Fact]
    public void LoadGame_SetsCreditsAndTheCurrentShip()
    {
        var journal = new InaraJournal();
        Apply(journal, Fileheader());

        var events = Apply(journal, LoadGame());

        Assert.Equal(new[] { "setCommanderCredits", "setCommanderShip" }, events.Select(e => e.Name));
        Assert.All(events, e => Assert.Equal("Jameson", e.Commander));
        Assert.Equal(12345678, (long?)events[0].Data["commanderCredits"]);
        Assert.Equal(0, (long?)events[0].Data["commanderLoan"]);
        var ship = events[1].Data;
        Assert.Equal("anaconda", (string?)ship["shipType"]);
        Assert.Equal(7, (long?)ship["shipGameID"]);
        Assert.Equal("Lucky", (string?)ship["shipName"]);
        Assert.Equal("JM-01", (string?)ship["shipIdent"]);
        Assert.True((bool?)ship["isCurrentShip"]);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero), events[0].Timestamp);
    }

    [Fact]
    public void OnFoot_SendsNoShip()
    {
        var journal = new InaraJournal();
        Apply(journal, Fileheader());

        Assert.Equal(new[] { "setCommanderCredits" }, Apply(journal, LoadGame(ship: "UtilitySuit_Class1")).Select(e => e.Name));
    }

    [Fact]
    public void Jump_IsTravel_WithTheShip()
    {
        var e = Assert.Single(Apply(Playing(), FsdJump()));

        Assert.Equal("addCommanderTravelFSDJump", e.Name);
        Assert.True(e.IsUrgent);
        Assert.Equal("Sol", (string?)e.Data["starsystemName"]);
        Assert.Equal("[0.0,0.0,0.0]", e.Data["starsystemCoords"]!.ToJsonString());
        Assert.Equal(8.53, (double?)e.Data["jumpDistance"]);
        Assert.Equal("anaconda", (string?)e.Data["shipType"]);
        Assert.Equal(7, (long?)e.Data["shipGameID"]);
        Assert.Null(e.Data["isTaxiShuttle"]);
    }

    [Fact]
    public void TaxiJump_IsMarked() =>
        Assert.True((bool?)Apply(Playing(), FsdJump(extra: ",\"Taxi\":true")).Single().Data["isTaxiShuttle"]);

    [Fact]
    public void Docking_IsTravel()
    {
        var e = Assert.Single(Apply(Playing(FsdJump()), Docked()));

        Assert.Equal("addCommanderTravelDock", e.Name);
        Assert.Equal("Sol", (string?)e.Data["starsystemName"]);
        Assert.Equal("Abraham Lincoln", (string?)e.Data["stationName"]);
        Assert.Equal(128016640, (long?)e.Data["marketID"]);
    }

    [Fact]
    public void Location_WhenDocked_NamesTheStation()
    {
        var e = Assert.Single(Apply(Playing(),
            """{"timestamp":"2026-12-04T14:00:00Z","event":"Location","Docked":true,"StationName":"Abraham Lincoln","MarketID":128016640,"StarSystem":"Sol","StarPos":[0,0,0]}"""));

        Assert.Equal("setCommanderTravelLocation", e.Name);
        Assert.Equal("Abraham Lincoln", (string?)e.Data["stationName"]);
    }

    [Fact]
    public void CarrierJump_CountsOnlyAboard()
    {
        const string aboard = """{"timestamp":"2026-12-04T14:00:00Z","event":"CarrierJump","Docked":true,"StationName":"X9Z-12X","MarketID":3700000000,"StarSystem":"Colonia","StarPos":[-9530.5,-910.3,19808.1]}""";
        const string away = """{"timestamp":"2026-12-04T14:00:00Z","event":"CarrierJump","Docked":false,"StarSystem":"Colonia","StarPos":[-9530.5,-910.3,19808.1]}""";

        var e = Assert.Single(Apply(Playing(), aboard));
        Assert.Equal("addCommanderTravelCarrierJump", e.Name);
        Assert.Equal("X9Z-12X", (string?)e.Data["stationName"]);
        Assert.Empty(Apply(Playing(), away));
    }

    [Fact]
    public void Landing_HasTheBodyAndCoordinates()
    {
        var e = Assert.Single(Apply(Playing(FsdJump()),
            """{"timestamp":"2026-12-04T14:00:00Z","event":"Touchdown","PlayerControlled":true,"StarSystem":"Sol","Body":"Moon","Latitude":12.5,"Longitude":-45.25}"""));

        Assert.Equal("addCommanderTravelLand", e.Name);
        Assert.Equal("Moon", (string?)e.Data["starsystemBodyName"]);
        Assert.Equal("[12.5,-45.25]", e.Data["starsystemBodyCoords"]!.ToJsonString());
        Assert.False(e.IsUrgent);
    }

    [Fact]
    public void RanksAndProgress()
    {
        var journal = Playing();

        var ranks = Assert.Single(Apply(journal,
            """{"timestamp":"2026-12-04T14:00:00Z","event":"Rank","Combat":5,"Trade":8,"Explore":6,"Soldier":0,"Exobiologist":2,"Empire":3,"Federation":4,"CQC":0}"""));
        Assert.Equal("setCommanderRankPilot", ranks.Name);
        Assert.Equal(8, ranks.Data.AsArray().Count);
        Assert.Equal("""{"rankName":"combat","rankValue":5}""", ranks.Data[0]!.ToJsonString());

        var progress = Assert.Single(Apply(journal,
            """{"timestamp":"2026-12-04T14:00:00Z","event":"Progress","Combat":50,"Trade":100}"""));
        Assert.Equal("""{"rankName":"combat","rankProgress":0.5}""", progress.Data[0]!.ToJsonString());
        Assert.Equal(1.0, (double?)progress.Data[1]!["rankProgress"]);
    }

    [Fact]
    public void Loadout_SendsTheShipAndItsModules()
    {
        const string loadout = """
            {"timestamp":"2026-12-04T14:00:00Z","event":"Loadout","Ship":"krait_mkii","ShipID":9,"ShipName":"Kite","ShipIdent":"KR-02","HullValue":44000000,"ModulesValue":30000000,"Rebuy":3700000,"MaxJumpRange":31.2,"CargoCapacity":32,
             "Modules":[{"Slot":"FrameShiftDrive","Item":"int_hyperdrive_size5_class5","On":true,"Priority":0,"Health":1.0,"Value":5103950,
               "Engineering":{"BlueprintName":"FSD_LongRange","Level":5,"Quality":1.0,"ExperimentalEffect":"special_fsd_heavy","Modifiers":[{"Label":"FSDOptimalMass","Value":1692.6,"OriginalValue":1050.0,"LessIsGood":0}]}},
              {"Slot":"Armour","Item":"krait_mkii_armour_grade1","On":true,"Priority":1,"Health":1.0}]}
            """;

        var events = Apply(Playing(), loadout.ReplaceLineEndings(""));

        Assert.Equal(new[] { "setCommanderShip", "setCommanderShipLoadout" }, events.Select(e => e.Name));
        Assert.Equal(44000000, (long?)events[0].Data["shipHullValue"]);
        Assert.Equal(31.2, (double?)events[0].Data["shipMaxJumpRange"]);
        Assert.Equal("krait_mkii", (string?)events[1].Data["shipType"]);
        var fsd = events[1].Data["shipLoadout"]![0]!;
        Assert.Equal("FrameShiftDrive", (string?)fsd["slotName"]);
        Assert.Equal("int_hyperdrive_size5_class5", (string?)fsd["itemName"]);
        Assert.Equal(5103950, (long?)fsd["itemValue"]);
        Assert.Equal("FSD_LongRange", (string?)fsd["engineering"]!["blueprintName"]);
        Assert.Equal(5, (long?)fsd["engineering"]!["blueprintLevel"]);
        Assert.Equal("""{"name":"FSDOptimalMass","value":1692.6,"originalValue":1050.0,"lessIsGood":false}""",
            fsd["engineering"]!["modifiers"]![0]!.ToJsonString());

        // Later travel names the new ship
        Assert.Equal("krait_mkii", (string?)Apply(Playing(loadout.ReplaceLineEndings("")), FsdJump()).Single().Data["shipType"]);
    }

    [Fact]
    public void Statistics_AreSentWhole()
    {
        var e = Assert.Single(Apply(Playing(),
            """{"timestamp":"2026-12-04T14:00:00Z","event":"Statistics","Bank_Account":{"Current_Wealth":123},"Combat":{"Bounties_Claimed":4}}"""));

        Assert.Equal("setCommanderGameStatistics", e.Name);
        Assert.Equal("""{"Bank_Account":{"Current_Wealth":123},"Combat":{"Bounties_Claimed":4}}""", e.Data.ToJsonString());
    }

    [Theory]
    [InlineData("3.8.0.407")]
    [InlineData("4.0.0.1450 beta")]
    public void OnlyTheLiveGame(string version)
    {
        var journal = new InaraJournal();
        Apply(journal, Fileheader(version));

        Assert.Empty(Apply(journal, LoadGame().Replace("4.2.0.100", version)));
        Assert.False(journal.IsLiveGame);
    }

    [Fact]
    public void NotWanted_FollowsTheGameButSendsNothing()
    {
        var journal = new InaraJournal();
        Apply(journal, Fileheader(), wanted: false);
        Assert.Empty(Apply(journal, LoadGame(), wanted: false));
        Apply(journal, FsdJump(), wanted: false);

        Assert.Equal("Sol", (string?)Apply(journal, Docked()).Single().Data["starsystemName"]);
    }

    [Fact]
    public void OtherEventsAndBrokenLines_AreIgnored()
    {
        var journal = Playing();
        Assert.Empty(journal.Apply("Music", """{"timestamp":"2026-12-04T14:00:00Z","event":"Music"}""", true));
        Assert.Empty(journal.Apply("FSDJump", "not json", true));
        Assert.False(InaraJournal.Handles("Music"));
        Assert.True(InaraJournal.Handles("Statistics"));
    }
}
