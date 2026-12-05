using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Eddn;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>System, body and scan data for EDDN, built from journal lines as EDMC builds it.</summary>
public sealed class EddnJournalTests
{
    internal const string Fileheader =
        """{"timestamp":"2026-12-05T12:00:00Z","event":"Fileheader","part":1,"gameversion":"4.2.0.100","build":"r310000/r0 "}""";

    internal const string LoadGame =
        """{"timestamp":"2026-12-05T12:00:05Z","event":"LoadGame","Commander":"Jameson","Horizons":true,"Odyssey":true,"gameversion":"4.2.0.100","build":"r310000/r0 "}""";

    internal const string FsdJump = """
        {"timestamp":"2026-12-05T12:01:00Z","event":"FSDJump","StarSystem":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,
         "StarPos":[-123.5,10.25,4000.0],"SystemAllegiance":"","SystemEconomy":"$economy_None;","SystemEconomy_Localised":"None",
         "JumpDist":64.2,"FuelUsed":5.1,"FuelLevel":26.9,"BoostUsed":2,"Body":"Byeia Aod ZF-P b19-2","BodyID":0,"BodyType":"Star",
         "Factions":[{"Name":"Local Party","FactionState":"None","Influence":0.5,"MyReputation":12.5,"HappiestSystem":true,"HomeSystem":true,"SquadronFaction":false}]}
        """;

    internal const string Scan = """
        {"timestamp":"2026-12-05T12:02:00Z","event":"Scan","ScanType":"Detailed","BodyName":"Byeia Aod ZF-P b19-2 1","BodyID":1,
         "StarSystem":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,"DistanceFromArrivalLS":412.5,"PlanetClass":"Water world",
         "Atmosphere":"","AtmosphereType":"None","Materials":[{"Name":"iron","Name_Localised":"Iron","Percent":20.1}],"WasDiscovered":false,"WasMapped":false}
        """;

    internal static readonly DateTimeOffset ScanTime = new(2026, 12, 5, 12, 2, 0, TimeSpan.Zero);

    private static List<EddnJournalMessage> Play(EddnJournal journal, params string[] lines) => Play(journal, true, lines);

    private static List<EddnJournalMessage> Play(EddnJournal journal, bool wanted, params string[] lines)
    {
        var output = new List<EddnJournalMessage>();
        foreach (var line in lines)
        {
            var name = (string)JsonNode.Parse(line)!["event"]!;
            journal.Apply(name, line, wanted, output);
        }
        return output;
    }

    private static string Schema(EddnJournalMessage m) => (string)m.Message["$schemaRef"]!;

    private static JsonObject Body(EddnJournalMessage m) => m.Message["message"]!.AsObject();

    [Fact]
    public void Jump_IsJournalMessage_WithoutPersonalData()
    {
        var sent = Assert.Single(Play(new EddnJournal(), Fileheader, LoadGame, FsdJump));

        Assert.Equal(EddnJournal.JournalSchema, Schema(sent));
        var header = sent.Message["header"]!;
        Assert.Equal("Jameson", (string?)header["uploaderID"]);
        Assert.Equal("ED Assistant", (string?)header["softwareName"]);
        Assert.Equal("4.2.0.100", (string?)header["gameversion"]);
        Assert.Equal("r310000/r0 ", (string?)header["gamebuild"]);

        var message = Body(sent);
        Assert.Equal("FSDJump", (string?)message["event"]);
        Assert.Equal(5068464031129, (long?)message["SystemAddress"]);
        Assert.True((bool?)message["odyssey"]);
        Assert.True((bool?)message["horizons"]);
        foreach (var key in new[] { "JumpDist", "FuelUsed", "FuelLevel", "BoostUsed", "SystemEconomy_Localised" })
            Assert.False(message.ContainsKey(key), key);
        var faction = message["Factions"]![0]!.AsObject();
        Assert.Equal("Local Party", (string?)faction["Name"]);
        foreach (var key in new[] { "MyReputation", "HappiestSystem", "HomeSystem", "SquadronFaction" })
            Assert.False(faction.ContainsKey(key), key);
    }

    [Fact]
    public void Scan_GetsTheSystemsPosition_AndLosesLocalisedNames()
    {
        var sent = Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, Scan);

        var scan = sent[1];
        Assert.Equal(ScanTime, scan.Timestamp);
        var message = Body(scan);
        Assert.Equal("Scan", (string?)message["event"]);
        Assert.Equal(new[] { -123.5, 10.25, 4000.0 }, message["StarPos"]!.AsArray().Select(n => (double)n!).ToArray());
        Assert.False(message["Materials"]![0]!.AsObject().ContainsKey("Name_Localised"));
    }

    [Fact]
    public void SaaSignalsFound_GetsTheSystemName()
    {
        const string saa = """{"timestamp":"2026-12-05T12:03:00Z","event":"SAASignalsFound","BodyName":"Byeia Aod ZF-P b19-2 1","SystemAddress":5068464031129,"BodyID":1,"Signals":[{"Type":"$SAA_SignalType_Biological;","Type_Localised":"Biological","Count":3}]}""";

        var message = Body(Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, saa)[1]);

        Assert.Equal("Byeia Aod ZF-P b19-2", (string?)message["StarSystem"]);
        Assert.NotNull(message["StarPos"]);
        Assert.False(message["Signals"]![0]!.AsObject().ContainsKey("Type_Localised"));
    }

    [Fact]
    public void LineOfAnotherSystem_IsNotSent()
    {
        var otherScan = Scan.Replace("5068464031129", "42");

        Assert.Single(Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, otherScan));
    }

    [Fact]
    public void BeforeTheFirstJump_NothingIsSent_TheSystemsPositionIsUnknown()
        => Assert.Empty(Play(new EddnJournal(), Fileheader, LoadGame, Scan));

    [Fact]
    public void Beta_IsNeverSent()
    {
        var beta = Fileheader.Replace("4.2.0.100", "4.3.0.1 beta");
        var load = LoadGame.Replace("4.2.0.100", "4.3.0.1 beta");

        Assert.Empty(Play(new EddnJournal(), beta, load, FsdJump, Scan));
    }

    [Fact]
    public void NotWanted_OnlyFollowsTheGame()
    {
        var journal = new EddnJournal();

        Assert.Empty(Play(journal, false, Fileheader, LoadGame, FsdJump));
        // The position learnt while off is used once sending is switched on
        Assert.Single(Play(journal, true, Scan));
        Assert.Equal("Jameson", journal.Commander);
    }

    [Fact]
    public void FssDiscoveryScan_DropsProgress()
    {
        const string honk = """{"timestamp":"2026-12-05T12:01:10Z","event":"FSSDiscoveryScan","Progress":0.42,"BodyCount":12,"NonBodyCount":3,"SystemName":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129}""";

        var sent = Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, honk)[1];

        Assert.Equal(EddnJournal.FssDiscoveryScanSchema, Schema(sent));
        Assert.False(Body(sent).ContainsKey("Progress"));
        Assert.Equal(12, (int?)Body(sent)["BodyCount"]);
        Assert.NotNull(Body(sent)["StarPos"]);
    }

    [Fact]
    public void CodexEntry_DropsPersonalFlags()
    {
        const string codex = """{"timestamp":"2026-12-05T12:05:00Z","event":"CodexEntry","EntryID":2100401,"Name":"$Codex_Ent_Fungoida_Setisis_Name;","Name_Localised":"Fungoida Setisis","SubCategory":"$Codex_SubCategory_Organic_Structures;","Category":"$Codex_Category_Biology;","Region":"$Codex_RegionName_18;","System":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,"BodyID":1,"Latitude":10.5,"Longitude":-20.1,"IsNewEntry":true,"NewTraitsDiscovered":false,"VoucherAmount":2500}""";

        var sent = Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, codex)[1];

        Assert.Equal(EddnJournal.CodexEntrySchema, Schema(sent));
        var message = Body(sent);
        Assert.False(message.ContainsKey("IsNewEntry"));
        Assert.False(message.ContainsKey("NewTraitsDiscovered"));
        Assert.False(message.ContainsKey("Name_Localised"));
        Assert.Equal(10.5, (double?)message["Latitude"]);
    }

    [Fact]
    public void ApproachSettlement_NeedsItsPosition()
    {
        const string near = """{"timestamp":"2026-12-05T12:06:00Z","event":"ApproachSettlement","Name":"Hodgkin Prospect","MarketID":3870000001,"SystemAddress":5068464031129,"BodyID":1,"BodyName":"Byeia Aod ZF-P b19-2 1","Latitude":1.5,"Longitude":2.5}""";
        var far = near.Replace(",\"Latitude\":1.5,\"Longitude\":2.5", "");

        var sent = Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, near, far);

        Assert.Equal(2, sent.Count);
        Assert.Equal(EddnJournal.ApproachSettlementSchema, Schema(sent[1]));
        Assert.Equal("Byeia Aod ZF-P b19-2", (string?)Body(sent[1])["StarSystem"]);
    }

    [Theory]
    [InlineData("""{"timestamp":"2026-12-05T12:07:00Z","event":"FSSAllBodiesFound","SystemName":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,"Count":12}""", EddnJournal.FssAllBodiesFoundSchema)]
    [InlineData("""{"timestamp":"2026-12-05T12:07:00Z","event":"FSSBodySignals","BodyName":"Byeia Aod ZF-P b19-2 1","BodyID":1,"SystemAddress":5068464031129,"Signals":[{"Type":"$SAA_SignalType_Geological;","Type_Localised":"Geological","Count":2}]}""", EddnJournal.FssBodySignalsSchema)]
    [InlineData("""{"timestamp":"2026-12-05T12:07:00Z","event":"NavBeaconScan","SystemAddress":5068464031129,"NumBodies":8}""", EddnJournal.NavBeaconScanSchema)]
    [InlineData("""{"timestamp":"2026-12-05T12:07:00Z","event":"ScanBaryCentre","StarSystem":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,"BodyID":3,"SemiMajorAxis":1.0}""", EddnJournal.ScanBaryCentreSchema)]
    public void OtherScans_UseTheirOwnSchema(string line, string schema)
    {
        var sent = Play(new EddnJournal(), Fileheader, LoadGame, FsdJump, line)[1];

        Assert.Equal(schema, Schema(sent));
        Assert.NotNull(Body(sent)["StarPos"]);
        Assert.Equal(5068464031129, (long?)Body(sent)["SystemAddress"]);
    }

    [Fact]
    public void Signals_GoTogether_WhenAnotherEventComes()
    {
        const string station = """{"timestamp":"2026-12-05T12:01:05Z","event":"FSSSignalDiscovered","SystemAddress":5068464031129,"SignalName":"Hodgkin Port","SignalType":"StationCoriolis","IsStation":true}""";
        const string uss = """{"timestamp":"2026-12-05T12:01:06Z","event":"FSSSignalDiscovered","SystemAddress":5068464031129,"SignalName":"$USS_HighGradeEmissions;","SignalName_Localised":"Unidentified signal source","USSType":"$USS_Type_VeryValuableSalvage;","SpawningState":"","SpawningFaction":"$faction_none;","ThreatLevel":0,"TimeRemaining":1500.5}""";
        const string mission = """{"timestamp":"2026-12-05T12:01:07Z","event":"FSSSignalDiscovered","SystemAddress":5068464031129,"SignalName":"$USS_MissionTarget;","USSType":"$USS_Type_MissionTarget;","ThreatLevel":0}""";
        const string music = """{"timestamp":"2026-12-05T12:01:08Z","event":"Music","MusicTrack":"Exploration"}""";

        var journal = new EddnJournal();
        Assert.Single(Play(journal, Fileheader, LoadGame, FsdJump, station, uss, mission));

        var sent = Assert.Single(Play(journal, music));
        Assert.Equal(EddnJournal.FssSignalDiscoveredSchema, Schema(sent));
        var message = Body(sent);
        Assert.Equal("FSSSignalDiscovered", (string?)message["event"]);
        Assert.Equal("Byeia Aod ZF-P b19-2", (string?)message["StarSystem"]);
        var signals = message["signals"]!.AsArray();
        Assert.Equal(2, signals.Count); // the mission target stays private
        var second = signals[1]!.AsObject();
        Assert.False(second.ContainsKey("TimeRemaining"));
        Assert.False(second.ContainsKey("SignalName_Localised"));
        Assert.False(second.ContainsKey("event"));
        Assert.Equal("2026-12-05T12:01:06Z", (string?)second["timestamp"]);
    }

    [Fact]
    public void Docking_IsFollowed()
    {
        const string docked = """{"timestamp":"2026-12-05T12:10:00Z","event":"Docked","StationName":"Hodgkin Port","StarSystem":"Byeia Aod ZF-P b19-2","SystemAddress":5068464031129,"MarketID":1,"ActiveFine":true,"Wanted":true,"CockpitBreach":false,"StationEconomy_Localised":"Industrial"}""";
        const string undocked = """{"timestamp":"2026-12-05T12:20:00Z","event":"Undocked","StationName":"Hodgkin Port","MarketID":1}""";
        var journal = new EddnJournal();

        var sent = Play(journal, Fileheader, LoadGame, FsdJump, docked);
        Assert.True(journal.IsDocked);
        var message = Body(sent[1]);
        Assert.False(message.ContainsKey("ActiveFine"));
        Assert.False(message.ContainsKey("Wanted"));
        Assert.False(message.ContainsKey("CockpitBreach"));
        Assert.NotNull(message["StarPos"]);

        Play(journal, undocked);
        Assert.False(journal.IsDocked);
    }

    [Fact]
    public void NewGameSession_ForgetsTheSystem()
    {
        var journal = new EddnJournal();
        Play(journal, Fileheader, LoadGame, FsdJump);

        Assert.Empty(Play(journal, Fileheader, LoadGame, Scan));
    }
}
