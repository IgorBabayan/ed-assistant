using System.Globalization;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Journal;

namespace ED.Assistant.Tests.Explorer;

/// <summary>Journal lines into discovery log entries: first discoveries, mapped bodies, footfalls, codex.</summary>
public sealed class DiscoveryRecorderTests
{
    private const long Sol = 10477373803;
    private const long Other = 2007;

    private static string Jump(long address, string name) =>
        $$"""{"timestamp":"2026-12-04T06:00:00Z","event":"FSDJump","StarSystem":"{{name}}","SystemAddress":{{address}}}""";

    private static string Scan(int bodyId, string name, bool discovered = false, bool mapped = false, bool footfalled = false,
        string planetClass = "Icy body", string terraform = "", long address = Sol, string scanType = "Detailed") =>
        $$"""{"timestamp":"2026-12-04T06:0{{bodyId % 10}}:00Z","event":"Scan","ScanType":"{{scanType}}","BodyName":"{{name}}","BodyID":{{bodyId}},"StarSystem":"Sol","SystemAddress":{{address}},"PlanetClass":"{{planetClass}}","TerraformState":"{{terraform}}","WasDiscovered":{{Lower(discovered)}},"WasMapped":{{Lower(mapped)}},"WasFootfalled":{{Lower(footfalled)}}}""";

    private static string Mapped(int bodyId, long address = Sol) =>
        $$"""{"timestamp":"2026-12-04T07:00:00Z","event":"SAAScanComplete","BodyName":"x","SystemAddress":{{address}},"BodyID":{{bodyId}},"ProbesUsed":5,"EfficiencyTarget":6}""";

    private static string Disembark(int bodyId, bool onPlanet = true, bool onStation = false) =>
        $$"""{"timestamp":"2026-12-04T08:00:00Z","event":"Disembark","SRV":false,"Taxi":false,"Multicrew":false,"ID":1,"StarSystem":"Sol","SystemAddress":{{Sol}},"Body":"x","BodyID":{{bodyId}},"OnStation":{{Lower(onStation)}},"OnPlanet":{{Lower(onPlanet)}}}""";

    private static string Codex(long entryId, bool isNew = true, long voucher = 2500, string region = "Inner Orion Spur") =>
        $$"""{"timestamp":"2026-12-04T09:00:00Z","event":"CodexEntry","EntryID":{{entryId}},"Name":"$Codex_Ent_Stratum_07_M_Name;","Name_Localised":"Stratum Tectonicas - Lime","SubCategory":"$Codex_SubCategory_Organic_Structures;","SubCategory_Localised":"Organic structures","Category":"$Codex_Category_Biology;","Category_Localised":"Biological and Geological","Region":"$Codex_RegionName_18;","Region_Localised":"{{region}}","System":"Sol","SystemAddress":{{Sol}},"BodyID":4,"IsNewEntry":{{Lower(isNew)}},"VoucherAmount":{{voucher.ToString(CultureInfo.InvariantCulture)}}}""";

    private static string Lower(bool value) => value ? "true" : "false";

    private static IReadOnlyList<ExplorerDiscovery> Record(params string[] lines) => Record([], lines);

    private static IReadOnlyList<ExplorerDiscovery> Record(IEnumerable<string> knownKeys, params string[] lines)
    {
        var recorder = new DiscoveryRecorder(knownKeys);
        foreach (var line in lines)
            recorder.Apply(line);
        return recorder.TakeNew();
    }

    [Fact]
    public void UndiscoveredScan_IsAFirstDiscovery()
    {
        var found = Assert.Single(Record(Jump(Sol, "Sol"), Scan(3, "Sol 3", planetClass: "Earthlike body", terraform: "Terraformable")));

        Assert.Equal(DiscoveryKind.FirstDiscovery, found.Kind);
        Assert.Equal("Sol 3", found.Name);
        Assert.Equal("Earthlike body (terraformable)", found.Detail);
        Assert.Equal("Sol", found.StarSystem);
        Assert.Equal(Sol, found.SystemAddress);
        Assert.Equal(3, found.BodyId);
        Assert.Equal(new DateTime(2026, 12, 4, 6, 3, 0, DateTimeKind.Utc), found.Date);
        Assert.Equal(DiscoveryRecorder.KeyOf(DiscoveryKind.FirstDiscovery, Sol, 3), found.Key);
    }

    [Fact]
    public void Star_IsDescribedByItsClass()
    {
        var line = $$"""{"timestamp":"2026-12-04T06:00:00Z","event":"Scan","ScanType":"AutoScan","BodyName":"Sol","BodyID":0,"StarSystem":"Sol","SystemAddress":{{Sol}},"StarType":"K","WasDiscovered":false,"WasMapped":false}""";

        Assert.Equal("Class K star", Assert.Single(Record(line)).Detail);
    }

    [Fact]
    public void AlreadyDiscovered_NavBeacon_BeltsAndOldJournals_RecordNothing()
    {
        var belt = $$"""{"timestamp":"2026-12-04T06:00:00Z","event":"Scan","ScanType":"Detailed","BodyName":"Sol A Belt Cluster 1","BodyID":9,"StarSystem":"Sol","SystemAddress":{{Sol}},"WasDiscovered":false,"WasMapped":false}""";
        var noFlags = $$"""{"timestamp":"2017-01-01T06:00:00Z","event":"Scan","BodyName":"Sol 5","BodyID":5,"StarSystem":"Sol","SystemAddress":{{Sol}},"PlanetClass":"Icy body"}""";

        Assert.Empty(Record(
            Scan(1, "Sol 1", discovered: true),
            Scan(2, "Sol 2", scanType: "NavBeaconDetail"),
            belt,
            noFlags,
            "not json \"Scan\"",
            """{"event":"Scan"}"""));
    }

    [Fact]
    public void MappingAnUnmappedBody_IsAFirstMapped()
    {
        var found = Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true, mapped: false, planetClass: "Water world"), Mapped(4));

        var mapped = Assert.Single(found);
        Assert.Equal(DiscoveryKind.FirstMapped, mapped.Kind);
        Assert.Equal("Sol 4", mapped.Name);
        Assert.Equal("Water world", mapped.Detail);
        Assert.Equal("Sol", mapped.StarSystem);
        Assert.Equal(new DateTime(2026, 12, 4, 7, 0, 0, DateTimeKind.Utc), mapped.Date);
    }

    [Fact]
    public void MappingWithoutAScan_OrOfAMappedBody_RecordsNothing()
    {
        Assert.Empty(Record(Jump(Sol, "Sol"), Mapped(4)));
        Assert.Empty(Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true, mapped: true), Mapped(4)));
    }

    [Fact]
    public void Jump_ForgetsThePreviousSystemsScans()
    {
        Assert.Empty(Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true), Jump(Other, "Other"), Jump(Sol, "Sol"), Mapped(4)));
    }

    [Fact]
    public void RunStartingMidSession_StillPairsAScanWithItsMapping()
    {
        // No Location or FSDJump read yet: the scan's own system address is enough
        var mapped = Assert.Single(Record(Scan(4, "Sol 4", discovered: true), Mapped(4)));
        Assert.Equal(DiscoveryKind.FirstMapped, mapped.Kind);
        Assert.Equal("Sol", mapped.StarSystem);
    }

    [Fact]
    public void WalkingOnAnUntroddenBody_IsAFirstFootfall()
    {
        var found = Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true, mapped: true, footfalled: false), Disembark(4));

        var footfall = Assert.Single(found);
        Assert.Equal(DiscoveryKind.FirstFootfall, footfall.Kind);
        Assert.Equal("Sol 4", footfall.Name);
    }

    [Fact]
    public void DisembarkingOnAStation_OrOnATroddenBody_RecordsNothing()
    {
        Assert.Empty(Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true, mapped: true), Disembark(4, onPlanet: false, onStation: true)));
        Assert.Empty(Record(Jump(Sol, "Sol"), Scan(4, "Sol 4", discovered: true, mapped: true, footfalled: true), Disembark(4)));
    }

    [Fact]
    public void NewCodexEntry_IsRecordedWithItsRegionAndVoucher()
    {
        var entry = Assert.Single(Record(Codex(2420407)));

        Assert.Equal(DiscoveryKind.Codex, entry.Kind);
        Assert.Equal("Stratum Tectonicas - Lime", entry.Name);
        Assert.Equal("Biological and Geological · Organic structures", entry.Detail);
        Assert.Equal("Inner Orion Spur", entry.Region);
        Assert.Equal("Sol", entry.StarSystem);
        Assert.Equal(4, entry.BodyId);
        Assert.Equal(2500, entry.Value);
        Assert.Equal(DiscoveryRecorder.CodexKey(2420407, "Inner Orion Spur"), entry.Key);
    }

    [Fact]
    public void CodexEntry_SeenBefore_IsSkipped_ButANewRegionCounts()
    {
        Assert.Empty(Record(Codex(2420407, isNew: false)));
        Assert.Equal(2, Record(Codex(2420407), Codex(2420407, region: "Outer Arm")).Count);
    }

    [Fact]
    public void SameDiscoveryTwice_OrAlreadyStored_IsRecordedOnce()
    {
        Assert.Single(Record(Scan(3, "Sol 3"), Scan(3, "Sol 3"), Codex(1), Codex(1)).Where(d => d.Kind == DiscoveryKind.FirstDiscovery));
        Assert.Empty(Record([DiscoveryRecorder.KeyOf(DiscoveryKind.FirstDiscovery, Sol, 3)], Scan(3, "Sol 3")));
    }

    [Fact]
    public void TakeNew_HandsEachEntryOverOnce_AndRememberedKeysAreSkipped()
    {
        var recorder = new DiscoveryRecorder([]);
        recorder.Apply(Scan(3, "Sol 3"));
        Assert.Equal(1, recorder.PendingChanges);
        Assert.Single(recorder.TakeNew());
        Assert.Equal(0, recorder.PendingChanges);

        recorder.Apply(Scan(3, "Sol 3"));
        Assert.Empty(recorder.TakeNew());

        recorder.Remember([DiscoveryRecorder.CodexKey(1, "Inner Orion Spur")]);
        recorder.Apply(Codex(1));
        Assert.Empty(recorder.TakeNew());
    }

    [Fact]
    public void LiveEntries_ByEventName_MatchFileLines()
    {
        var recorder = new DiscoveryRecorder([]);
        recorder.Apply("FSDJump", Jump(Sol, "Sol"));
        recorder.Apply("Scan", Scan(4, "Sol 4", discovered: false));
        recorder.Apply("SAAScanComplete", Mapped(4));
        recorder.Apply("Music", Scan(5, "Not a scan event"));

        Assert.Equal(new[] { DiscoveryKind.FirstDiscovery, DiscoveryKind.FirstMapped }, recorder.TakeNew().Select(d => d.Kind));
    }
}
