using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Tests.State;

public class JournalStateApplierTests
{
    private const string Bio = "$SAA_SignalType_Biological;";

    private static string Jump(long system, string name = "Sol") =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"FSDJump","StarSystem":"{{name}}","SystemAddress":{{system}},"JumpDist":7.5}""";

    private static string Location(long system, string eventName = "Location") =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"{{eventName}}","StarSystem":"S{{system}}","SystemAddress":{{system}}}""";

    private static string Scan(long system, int body, bool wasFootfalled = false) =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","BodyID":{{body}},"BodyName":"B{{body}}","SystemAddress":{{system}},"PlanetClass":"Rocky body","WasFootfalled":{{(wasFootfalled ? "true" : "false")}}}""";

    private static string Organic(long system, int body, string scanType, string species = "$Codex_Ent_Bacterial_01_Name;") =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"ScanOrganic","ScanType":"{{scanType}}","Genus":"$Codex_Ent_Bacterial_Genus_Name;","Species":"{{species}}","Body":{{body}},"SystemAddress":{{system}}}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task KeepsTheLastValueOfSingletonEvents()
    {
        var state = await ApplyAsync(
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Commander","Name":"Old","FID":"F1"}""",
            """{"timestamp":"2026-01-01T10:00:01Z","event":"Commander","Name":"Jameson","FID":"F1"}""");

        Assert.Equal("Jameson", state.Commander?.Name);
    }

    [Fact]
    public async Task FsdJump_ClearsPreviousSystemData()
    {
        var state = await ApplyAsync(
            Location(1),
            Scan(1, 2),
            Organic(1, 2, "Log"),
            Jump(2, "Achenar"));

        Assert.Empty(state.Scans);
        Assert.Empty(state.Organics);
        Assert.Null(state.Location);
        Assert.Equal("Achenar", state.FSDJump?.StarSystem);
        Assert.Equal(2L, state.CurrentSystemAddress);
    }

    [Fact]
    public async Task Location_InTheSameSystem_KeepsData()
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 2), Location(1));

        Assert.Single(state.Scans);
        Assert.NotNull(state.FSDJump);
        Assert.Equal(1L, state.Location?.SystemAddress);
    }

    [Theory]
    [InlineData("Location")]
    [InlineData("CarrierJump")]
    public async Task Location_InAnotherSystem_ClearsData(string eventName)
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 2), Location(9, eventName));

        Assert.Empty(state.Scans);
        Assert.Null(state.FSDJump);
        Assert.Equal(9L, state.CurrentSystemAddress);
    }

    [Fact]
    public async Task ScansAreKeyedByBodyId()
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 2), Scan(1, 2), Scan(1, 3));

        Assert.Equal(new[] { 2, 3 }, state.Scans.Keys.Order());
    }

    private static string OrganicAt(string time, long system, int body, string scanType,
        string species = "$Codex_Ent_Bacterial_01_Name;", string name = "Bacterium Aurasus") =>
        $$"""{"timestamp":"2026-01-01T10:{{time}}Z","event":"ScanOrganic","ScanType":"{{scanType}}","Genus":"$Codex_Ent_Bacterial_Genus_Name;","Species":"{{species}}","Species_Localised":"{{name}}","Body":{{body}},"SystemAddress":{{system}}}""";

    [Fact]
    public async Task ThirdSample_RecordsTheSpeciesOnce()
    {
        var state = await ApplyAsync(
            Jump(1),
            Scan(1, 5, wasFootfalled: false),
            OrganicAt("01:00", 1, 5, "Log"),
            OrganicAt("02:00", 1, 5, "Sample"),
            OrganicAt("03:00", 1, 5, "Sample"),
            OrganicAt("03:00", 1, 5, "Analyse"));

        var sampled = Assert.Single(state.PendingEvaluatorChanges.OfType<OrganicSampled>());
        Assert.Equal(1L, sampled.SystemAddress);
        Assert.Equal(5, sampled.BodyId);
        Assert.Equal("$Codex_Ent_Bacterial_01_Name;", sampled.SpeciesId);
        Assert.Equal(new DateTime(2026, 1, 1, 10, 3, 0, DateTimeKind.Utc), sampled.Timestamp.ToUniversalTime());
        Assert.True(sampled.HasFirstFootStep);
        Assert.Equal(4, state.Organics.Count);
    }

    [Fact]
    public async Task TwoOfThreeSamples_AreNotCollected()
    {
        // The bug: the second sample used to record the species in the Evaluator
        var state = await ApplyAsync(
            Jump(1),
            Scan(1, 5),
            OrganicAt("01:00", 1, 5, "Log"),
            OrganicAt("02:00", 1, 5, "Sample"));

        Assert.Empty(state.PendingEvaluatorChanges.OfType<OrganicSampled>());

        // ...and removes what an older version recorded at that second sample
        var incomplete = Assert.Single(state.PendingEvaluatorChanges.OfType<OrganicSampleIncomplete>());
        Assert.Equal(new DateTime(2026, 1, 1, 10, 2, 0, DateTimeKind.Utc), incomplete.Timestamp.ToUniversalTime());
        Assert.Equal(5, incomplete.BodyId);
    }

    [Fact]
    public async Task Analyse_OnFootfalledBody_HasNoFirstFootStep()
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 5, wasFootfalled: true), Organic(1, 5, "Analyse"));

        var change = Assert.IsType<OrganicSampled>(Assert.Single(state.PendingEvaluatorChanges));
        Assert.False(change.HasFirstFootStep);
    }

    [Fact]
    public async Task Samples_RaiseOneAlertPerSample()
    {
        var state = await ApplyAsync(
            Jump(1),
            OrganicAt("01:00", 1, 5, "Log"),
            OrganicAt("02:00", 1, 5, "Sample"),
            OrganicAt("03:00", 1, 5, "Sample"),
            OrganicAt("03:00", 1, 5, "Analyse"));

        var samples = state.PendingAnnouncements.OfType<SampleAlert>().ToArray();
        Assert.Equal(new[] { 1, 2, 3 }, samples.Select(a => a.Samples));
        Assert.All(samples, a => Assert.Equal("Bacterium Aurasus", a.Species));
        Assert.All(samples, a => Assert.Equal(5, a.BodyId));
        Assert.All(samples, a => Assert.Equal("$Codex_Ent_Bacterial_01_Name;", a.SpeciesId));
    }

    [Fact]
    public async Task Samples_KnowTheBodyAndTheFirstFootfallBonus()
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 5, wasFootfalled: false), OrganicAt("01:00", 1, 5, "Log"));

        var sample = Assert.Single(state.PendingAnnouncements.OfType<SampleAlert>());
        Assert.Equal("B5", sample.BodyName);
        Assert.True(sample.FirstFootfall);
    }

    private static string StarScan(long system, string name, bool wasDiscovered, double distance = 0) =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","ScanType":"AutoScan","BodyID":0,"BodyName":"{{name}}","StarSystem":"{{name}}","SystemAddress":{{system}},"StarType":"M","DistanceFromArrivalLS":{{distance}},"WasDiscovered":{{(wasDiscovered ? "true" : "false")}}}""";

    [Fact]
    public async Task UndiscoveredArrivalStar_IsAnnouncedOnce()
    {
        var state = await ApplyAsync(Jump(1, "Byeia"), StarScan(1, "Byeia", wasDiscovered: false), StarScan(1, "Byeia", wasDiscovered: false));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<UndiscoveredSystemAlert>());
        Assert.Equal("Byeia", alert.SystemName);
        Assert.Equal("M", alert.StarType);
    }

    [Theory]
    [InlineData(true, 0)]   // discovered already
    [InlineData(false, 120)] // not the arrival star
    public async Task OtherStars_AreNotUndiscoveredSystems(bool wasDiscovered, double distance)
    {
        var state = await ApplyAsync(Jump(1, "Byeia"), StarScan(1, "Byeia", wasDiscovered, distance));

        Assert.Empty(state.PendingAnnouncements.OfType<UndiscoveredSystemAlert>());
    }

    private static string Disembark(long system, int body, bool onPlanet = true) =>
        $$"""{"timestamp":"2026-01-01T10:05:00Z","event":"Disembark","SRV":false,"Taxi":false,"Multicrew":false,"ID":31,"StarSystem":"S","SystemAddress":{{system}},"Body":"B{{body}}","BodyID":{{body}},"OnStation":false,"OnPlanet":{{(onPlanet ? "true" : "false")}}}""";

    [Fact]
    public async Task Disembark_OnAnUnwalkedBody_IsAFirstFootfall_Once()
    {
        var state = await ApplyAsync(Jump(1), Scan(1, 5, wasFootfalled: false), Disembark(1, 5), Disembark(1, 5));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<FirstFootfallAlert>());
        Assert.Equal("B5", alert.BodyName);
        Assert.Contains((1L, 5), state.Footfalls);
    }

    [Fact]
    public async Task Disembark_OnAWalkedBody_OrInSpace_IsNotAFirstFootfall()
    {
        var walked = await ApplyAsync(Jump(1), Scan(1, 5, wasFootfalled: true), Disembark(1, 5));
        var station = await ApplyAsync(Jump(1), Scan(1, 5), Disembark(1, 5, onPlanet: false));

        Assert.Empty(walked.PendingAnnouncements.OfType<FirstFootfallAlert>());
        Assert.Empty(station.PendingAnnouncements.OfType<FirstFootfallAlert>());
    }

    [Fact]
    public async Task SellOrganicData_IsRecorded()
    {
        var state = await ApplyAsync(
            """{"timestamp":"2026-01-01T10:00:00Z","event":"SellOrganicData","MarketID":1,"BioData":[{"Genus":"g","Species":"s1"},{"Genus":"g","Species":"s2"}]}""");

        var sold = Assert.IsType<OrganicDataSold>(Assert.Single(state.PendingEvaluatorChanges));
        Assert.Equal(new[] { "s1", "s2" }, sold.SpeciesIds);
    }

    [Fact]
    public async Task BiologicalSignals_RaiseAlerts()
    {
        var state = await ApplyAsync(
            Jump(1),
            $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"FSSBodySignals","BodyID":4,"BodyName":"B4","SystemAddress":1,"Signals":[{"Type":"{{Bio}}","Count":3},{"Type":"$SAA_SignalType_Geological;","Count":2}]}""",
            """{"timestamp":"2026-01-01T10:00:00Z","event":"FSSBodySignals","BodyID":6,"BodyName":"B6","SystemAddress":1,"Signals":[{"Type":"$SAA_SignalType_Geological;","Count":2}]}""",
            $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"SAASignalsFound","BodyID":4,"BodyName":"B4","SystemAddress":1,"Signals":[{"Type":"{{Bio}}","Count":2}],"Genuses":[{"Genus":"$Codex_Ent_Bacterial_Genus_Name;","Genus_Localised":"Bacterium"},{"Genus":"$Codex_Ent_Bacterial_Genus_Name;","Genus_Localised":"Bacterium"},{"Genus":"$Codex_Ent_Stratum_Genus_Name;"}]}""");

        Assert.Collection(state.PendingAlerts,
            a =>
            {
                Assert.Equal(4, a.BodyId);
                Assert.Equal(3, a.Count);
                Assert.Null(a.Genera);
            },
            a =>
            {
                Assert.Equal(4, a.BodyId);
                Assert.Equal(2, a.Count);
                Assert.Equal(new[] { "Bacterium", "$Codex_Ent_Stratum_Genus_Name;" }, a.Genera);
            });
        Assert.Equal(2, state.FSSSignals.Count);
        Assert.Single(state.SAASignals);
    }

    [Fact]
    public async Task SystemSignals_AreDeduplicated()
    {
        const string signal =
            """{"timestamp":"2026-01-01T10:00:00Z","event":"FSSSignalDiscovered","SystemAddress":1,"SignalName":"$USS;","SignalType":"USS","USSType":"$USS_Type_Salvage;","ThreatLevel":1}""";

        var state = await ApplyAsync(Jump(1), signal, signal);

        Assert.Single(state.SystemSignals);
    }

    [Fact]
    public async Task RecentEvents_SkipBookkeepingEvents_AndLastEventIsTracked()
    {
        var state = await ApplyAsync(
            Jump(1),
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Commander","Name":"Jameson"}""",
            Scan(1, 2));

        Assert.Collection(state.RecentEvents,
            e => Assert.IsType<FSDJumpEvent>(e),
            e => Assert.IsType<ScanEvent>(e));
        Assert.IsType<ScanEvent>(state.LastEvent);
    }

    [Fact]
    public async Task RawLog_KeepsEveryNonBlankLine()
    {
        var state = await ApplyAsync(
            Jump(1),
            "",
            "   ",
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Music","MusicTrack":"Exploration"}""");

        Assert.Equal(2, state.Log.GetSince(0).Count);
    }

    [Fact]
    public async Task ApplyFromFilesAsync_ReadsFilesInOrder()
    {
        var folder = Directory.CreateTempSubdirectory("ed-assistant-tests-");
        try
        {
            var first = Path.Combine(folder.FullName, "Journal.1.log");
            var second = Path.Combine(folder.FullName, "Journal.2.log");
            await File.WriteAllLinesAsync(first, new[] { Jump(1, "First"), Scan(1, 2) });
            await File.WriteAllLinesAsync(second, new[] { Jump(2, "Second") });

            var state = new JournalState();
            await new JournalStateApplier().ApplyFromFilesAsync(state, [first, second]);

            Assert.Equal("Second", state.FSDJump?.StarSystem);
            Assert.Empty(state.Scans);
            Assert.Equal(3, state.Log.GetSince(0).Count);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private const string MaterialsAtLogin =
        """{"timestamp":"2026-01-01T10:00:00Z","event":"Materials","Raw":[{"Name":"iron","Count":10},{"Name":"arsenic","Count":4}],"Manufactured":[{"Name":"chemicalmanipulators","Name_Localised":"Chemical Manipulators","Count":2}],"Encoded":[{"Name":"dataminedwake","Name_Localised":"Datamined Wake Exceptions","Count":3}]}""";

    [Fact]
    public async Task MaterialCounts_FollowEveryChangeAfterLogin()
    {
        var state = await ApplyAsync(
            // Before the snapshot: nothing to apply it to
            """{"timestamp":"2026-01-01T09:59:00Z","event":"MaterialCollected","Category":"Raw","Name":"iron","Count":50}""",
            MaterialsAtLogin,
            """{"timestamp":"2026-01-01T10:01:00Z","event":"MaterialCollected","Category":"Raw","Name":"iron","Count":3}""",
            """{"timestamp":"2026-01-01T10:02:00Z","event":"MaterialDiscarded","Category":"Raw","Name":"arsenic","Count":1}""",
            """{"timestamp":"2026-01-01T10:03:00Z","event":"MaterialTrade","MarketID":1,"TraderType":"raw","Paid":{"Material":"iron","Category":"Raw","Quantity":6},"Received":{"Material":"zinc","Category":"Raw","Quantity":1}}""",
            """{"timestamp":"2026-01-01T10:04:00Z","event":"EngineerCraft","Slot":"FrameShiftDrive","Module":"int_hyperdrive_size5_class5","Ingredients":[{"Name":"arsenic","Count":1},{"Name":"chemicalmanipulators","Name_Localised":"Chemical Manipulators","Count":1},{"Name":"dataminedwake","Name_Localised":"Datamined Wake Exceptions","Count":1}],"Engineer":"Felicity Farseer","EngineerID":300100,"BlueprintID":128673694,"BlueprintName":"FSD_LongRange","Level":5,"Quality":0.5}""",
            """{"timestamp":"2026-01-01T10:05:00Z","event":"Synthesis","Name":"FSD Basic","Materials":[{"Name":"iron","Count":1},{"Name":"vanadium","Count":1}]}""",
            """{"timestamp":"2026-01-01T10:06:00Z","event":"MissionCompleted","Faction":"F","Name":"Mission_Delivery","MissionID":1,"MaterialsReward":[{"Name":"dataminedwake","Name_Localised":"Datamined Wake Exceptions","Category":"$MICRORESOURCE_CATEGORY_Encoded;","Count":2}]}""",
            """{"timestamp":"2026-01-01T10:07:00Z","event":"TechnologyBroker","BrokerType":"guardian","Materials":[{"Name":"iron","Count":2,"Category":"Raw"}],"Commodities":[{"Name":"gold","Count":10}]}""",
            """{"timestamp":"2026-01-01T10:08:00Z","event":"EngineerContribution","Engineer":"Felicity Farseer","EngineerID":300100,"Type":"Materials","Material":"chemicalmanipulators","Quantity":1,"TotalQuantity":1}""",
            """{"timestamp":"2026-01-01T10:09:00Z","event":"EngineerContribution","Engineer":"Elvira Martuuk","EngineerID":300160,"Type":"Commodity","Commodity":"soontillrelics","Quantity":3,"TotalQuantity":3}""",
            """{"timestamp":"2026-01-01T10:10:00Z","event":"ScientificResearch","MarketID":1,"Name":"arsenic","Category":"Raw","Count":1}""");

        var inventory = state.Inventory;
        Assert.True(inventory.IsKnown);
        Assert.Equal(10 + 3 - 6 - 1 - 2, inventory["iron"]);
        Assert.Equal(1, inventory["zinc"]);
        Assert.Equal(4 - 1 - 1 - 1, inventory["arsenic"]);
        Assert.Equal(0, inventory["chemicalmanipulators"]);
        Assert.Equal(3 - 1 + 2, inventory["dataminedwake"]);
        Assert.Equal(0, inventory["vanadium"]);
        Assert.Equal(0, inventory["gold"]);

        // Read for the counts only: not recent events
        Assert.DoesNotContain(state.RecentEvents, e => e.Event is "MaterialCollected" or "EngineerCraft" or "MissionCompleted");
    }

    [Fact]
    public async Task MaterialCounts_RestartAtEachLogin_AndSnapshotsShareThem()
    {
        var state = await ApplyAsync(
            MaterialsAtLogin,
            """{"timestamp":"2026-01-01T10:01:00Z","event":"MaterialCollected","Category":"Raw","Name":"iron","Count":3}""",
            MaterialsAtLogin);

        Assert.Equal(10, state.Inventory["iron"]);
        Assert.Same(state.Inventory, state.CreateSnapshot().Inventory);
        Assert.False(new JournalState().Inventory.IsKnown);
    }
}
