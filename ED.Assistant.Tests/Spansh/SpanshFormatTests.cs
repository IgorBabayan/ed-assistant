using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Tests.Spansh;

/// <summary>Spansh routes from a results link, the results API reply, or a CSV export.</summary>
public sealed class SpanshFormatTests
{
    private const string Job = "9B0B4F4E-6F2B-11EF-9B3A-6B3F1D2A0C11";

    [Theory]
    [InlineData("https://spansh.co.uk/riches/results/" + Job + "?min_value=1000000", ExpeditionKind.RoadToRiches)]
    [InlineData("https://www.spansh.co.uk/exobiology/results/" + Job, ExpeditionKind.Exobiology)]
    [InlineData("spansh.co.uk/plotter/results/" + Job + "?efficiency=60", ExpeditionKind.Route)]
    [InlineData("https://spansh.co.uk/api/results/" + Job, ExpeditionKind.Route)]
    [InlineData("  " + Job + "  ", ExpeditionKind.Route)]
    public void Link_GivesTheJob(string link, ExpeditionKind kind)
    {
        Assert.True(SpanshFormat.TryParseLink(link, out var job, out var parsed));
        Assert.Equal((Job, kind), (job, parsed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://spansh.co.uk/riches")]
    [InlineData("https://example.com/riches/results/" + Job)]
    [InlineData("https://spansh.co.uk/riches/results/<script>")]
    [InlineData("not a link at all")]
    public void Link_Rejected(string? link) => Assert.False(SpanshFormat.TryParseLink(link, out _, out _));

    [Fact]
    public void RoadToRichesCsv_OneStopPerSystem_MappingValueFirst()
    {
        const string csv = "﻿\"System Name\",\"Body Name\",\"Body Subtype\",\"Is Terraformable\",\"Distance To Arrival\",\"Estimated Scan Value\",\"Estimated Mapping Value\",\"Jumps\"\r\n" +
                           "\"Col 285 Sector YU-F c11-1\",\"Col 285 Sector YU-F c11-1 1\",\"High metal content world\",\"Yes\",\"377\",\"145263\",\"728454\",\"2\"\r\n" +
                           "\"Col 285 Sector YU-F c11-1\",\"Col 285 Sector YU-F c11-1 2\",\"Water world\",\"No\",\"1210\",\"99000\",\"0\",\"2\"\r\n" +
                           "\r\n" +
                           "\"Synuefe AB-C d13-7\",\"Synuefe AB-C d13-7 A 1\",\"Earth-like world\",\"No\",\"88\",\"270000\",\"1100000\",\"1\"\r\n";

        Assert.True(SpanshFormat.TryParseCsv(csv, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.RoadToRiches, kind);
        Assert.Equal(new[] { "Col 285 Sector YU-F c11-1", "Synuefe AB-C d13-7" }, stops.Select(s => s.System));
        Assert.Equal(2, stops[0].Jumps);
        Assert.Equal(new long[] { 728_454, 99_000 }, stops[0].Bodies.Select(b => b.Value));
        Assert.Equal("Water world", stops[0].Bodies[1].Subtype);
        Assert.Equal(827_454, stops[0].Value);
    }

    [Fact]
    public void ExomasteryCsv_SpeciesOfABodyAddUp()
    {
        const string csv = "System Name,Body Name,Body Subtype,Distance To Arrival,Landmark Subtype,Landmark Value,Jumps\n" +
                           "Phroi Pri XO-Z d13-3,Phroi Pri XO-Z d13-3 4 a,Rocky body,550,Stratum Tectonicas,19010800,3\n" +
                           "Phroi Pri XO-Z d13-3,Phroi Pri XO-Z d13-3 4 a,Rocky body,550,Bacterium Informem,8418000,3\n";

        Assert.True(SpanshFormat.TryParseCsv(csv, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Exobiology, kind);
        var body = Assert.Single(Assert.Single(stops).Bodies);
        Assert.Equal(27_428_800, body.Value);
        Assert.Equal("Stratum Tectonicas, Bacterium Informem", body.Species);
    }

    [Fact]
    public void NeutronCsv_AndQuotedCommas()
    {
        const string csv = "System Name,Distance To Arrival,Distance Remaining,Neutron Star,Jumps\n" +
                           "Sol,0,\"22,000.5\",No,0\n" +
                           "\"Odd, \"\"quoted\"\" name\",0,21000,Yes,1\n";

        Assert.True(SpanshFormat.TryParseCsv(csv, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Route, kind);
        Assert.Equal(new[] { "Sol", "Odd, \"quoted\" name" }, stops.Select(s => s.System));
        Assert.All(stops, s => Assert.Empty(s.Bodies));
    }

    [Theory]
    [InlineData("", "The file is empty.")]
    [InlineData("Name,Jumps\nSol,1\n", "Not a Spansh route: the file has no \"System Name\" column.")]
    [InlineData("System Name,Jumps\n,1\n", "The file has no systems.")]
    public void Csv_Rejected(string csv, string message)
    {
        Assert.False(SpanshFormat.TryParseCsv(csv, out _, out _, out var error));
        Assert.Equal(message, error);
    }

    [Fact]
    public void Results_RoadToRiches()
    {
        const string json = """
            {"status":"ok","result":[
              {"name":"Col 285 Sector YU-F c11-1","jumps":2,"id64":123,"bodies":[
                {"name":"Col 285 Sector YU-F c11-1 1","subtype":"High metal content world","is_terraformable":true,"distance_to_arrival":377,"estimated_scan_value":145263,"estimated_mapping_value":728454},
                {"name":"Col 285 Sector YU-F c11-1 2","subtype":"Water world","estimated_scan_value":99000,"estimated_mapping_value":0}]},
              {"name":"Empty","jumps":1,"bodies":[]}]}
            """;

        Assert.True(SpanshFormat.TryParseResults(json, ExpeditionKind.Route, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.RoadToRiches, kind);
        Assert.Equal(2, stops.Count);
        Assert.Equal(new long[] { 728_454, 99_000 }, stops[0].Bodies.Select(b => b.Value));
        Assert.Empty(stops[1].Bodies);
    }

    [Fact]
    public void Results_EarthLikeRoute_KeepsBodyNames()
    {
        // The shape Spansh's "earth" plotter answers with: no landmarks, landmark_value null
        const string json = """
            {"job":"955EAB02-EFB7-11F1-86F3-E6C52B81B4CB","state":"completed","status":"ok","result":[
              {"name":"Sol","id64":10477373803,"jumps":1,"x":0,"y":0,"z":0,"bodies":[]},
              {"name":"137 G. Carinae","id64":1,"jumps":3,"x":217.72,"y":-40.5,"z":52.56,"bodies":[
                {"id":1080864032142910644,"id64":1080864032142910644,"name":"137 G. Carinae C 6","type":"Planet","subtype":"Earth-like world",
                 "distance_to_arrival":33208.75,"estimated_mapping_value":1299863,"estimated_scan_value":299968,"is_terraformable":false,"landmark_value":null}]}]}
            """;

        Assert.True(SpanshFormat.TryParseLink("https://www.spansh.co.uk/earth/results/955EAB02-EFB7-11F1-86F3-E6C52B81B4CB?from=10477373803&radius=500", out var job, out var hint));
        Assert.Equal(("955EAB02-EFB7-11F1-86F3-E6C52B81B4CB", ExpeditionKind.RoadToRiches), (job, hint));
        Assert.True(SpanshFormat.TryParseResults(json, hint, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.RoadToRiches, kind);
        var body = Assert.Single(stops[1].Bodies);
        Assert.Equal(("137 G. Carinae C 6", "Earth-like world", 1_299_863L), (body.Name, body.Subtype, body.Value));
    }

    [Fact]
    public void EarthLikeCsv_KeepsBodyNames()
    {
        const string csv = "\"System Name\",\"Body Name\",\"Body Subtype\",\"Is Terraformable\",\"Distance To Arrival\",\"Estimated Scan Value\",\"Estimated Mapping Value\",\"Jumps\"\n" +
                           "\"137 G. Carinae\",\"137 G. Carinae C 6\",\"Earth-like world\",\"No\",\"33209\",\"299968\",\"1299863\",\"3\"\n";

        Assert.True(SpanshFormat.TryParseCsv(csv, out _, out var stops, out _));

        var body = Assert.Single(Assert.Single(stops).Bodies);
        Assert.Equal(("137 G. Carinae C 6", "Earth-like world"), (body.Name, body.Subtype));
    }

    [Fact]
    public void Results_Exomastery_SpeciesMostValuableFirst()
    {
        const string json = """
            {"result":[{"name":"Phroi Pri XO-Z d13-3","jumps":3,"bodies":[
              {"name":"Phroi Pri XO-Z d13-3 4 a","subtype":"Rocky body","landmark_value":27428800,"landmarks":[
                {"subtype":"Bacterium Informem","value":8418000,"count":1},
                {"subtype":"Stratum Tectonicas","value":19010800,"count":2}]}]}]}
            """;

        Assert.True(SpanshFormat.TryParseResults(json, ExpeditionKind.Route, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Exobiology, kind);
        var body = Assert.Single(Assert.Single(stops).Bodies);
        Assert.Equal((27_428_800L, "Stratum Tectonicas, Bacterium Informem"), (body.Value, body.Species));
    }

    [Fact]
    public void Results_NeutronRoute()
    {
        const string json = """{"result":{"system_jumps":[{"system":"Sol","jumps":0,"neutron_star":false},{"system":"Jackson's Lighthouse","jumps":3,"neutron_star":true}]}}""";

        Assert.True(SpanshFormat.TryParseResults(json, ExpeditionKind.Exobiology, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Route, kind);
        Assert.Equal(new[] { ("Sol", 0), ("Jackson's Lighthouse", 3) }, stops.Select(s => (s.System, s.Jumps)));
    }

    [Fact]
    public void Results_FleetCarrierRoute_EachEntryIsOneJump()
    {
        // Carrier entries carry no "jumps": every one is a single carrier jump, the first the start
        const string json = """{"result":{"jumps":[{"name":"Byooe Aoscs MX-B d13-62","distance":0,"fuel_used":0},{"name":"Byooe Aoscs OH-M d7-71","distance":481.66,"fuel_used":128},{"name":"Byooe Aoscs SE-I b10-4","distance":498.41,"fuel_used":132}]}}""";

        Assert.True(SpanshFormat.TryParseResults(json, ExpeditionKind.Route, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Route, kind);
        Assert.Equal(new[] { ("Byooe Aoscs MX-B d13-62", 0), ("Byooe Aoscs OH-M d7-71", 1), ("Byooe Aoscs SE-I b10-4", 1) },
            stops.Select(s => (s.System, s.Jumps)));
    }

    [Fact]
    public void RepairCarrierJumps_SavedCarrierRoute_OneJumpPerStop()
    {
        IReadOnlyList<ExpeditionStop> saved = [new("A", 0, []), new("B", 0, []), new("C", 0, [])];

        Assert.Equal(new[] { 0, 1, 1 }, SpanshFormat.RepairCarrierJumps(ExpeditionKind.Route, saved).Select(s => s.Jumps));
    }

    [Fact]
    public void RepairCarrierJumps_LeavesOtherRoutesAlone()
    {
        IReadOnlyList<ExpeditionStop> neutron = [new("A", 0, []), new("B", 3, []), new("C", 0, [])];
        IReadOnlyList<ExpeditionStop> riches = [new("A", 0, []), new("B", 0, [])];
        IReadOnlyList<ExpeditionStop> single = [new("A", 0, [])];

        Assert.Same(neutron, SpanshFormat.RepairCarrierJumps(ExpeditionKind.Route, neutron));
        Assert.Same(riches, SpanshFormat.RepairCarrierJumps(ExpeditionKind.RoadToRiches, riches));
        Assert.Same(single, SpanshFormat.RepairCarrierJumps(ExpeditionKind.Route, single));
    }

    [Fact]
    public void FleetCarrierCsv_JumpsFromJumpsLeft()
    {
        const string csv = """
            System Name,Distance,Distance Remaining,Jumps Left,Fuel Left,Tritium in market,Fuel Used,Icy Ring,Pristine,Restock Tritium
            Byooe Aoscs MX-B d13-62,0,46737.45,94,1000,0,0,No,No,No
            Byooe Aoscs OH-M d7-71,481.66,46257.09,93,872,0,128,No,No,No
            Byooe Aoscs SE-I b10-4,498.41,45762.61,92,740,0,132,No,No,No
            """;

        Assert.True(SpanshFormat.TryParseCsv(csv, out var kind, out var stops, out _));

        Assert.Equal(ExpeditionKind.Route, kind);
        Assert.Equal(new[] { 0, 1, 1 }, stops.Select(s => s.Jumps));
    }

    [Theory]
    [InlineData("{ broken", "Spansh's reply isn't a route.")]
    [InlineData("""{"status":"queued"}""", "Spansh's reply has no route in it.")]
    [InlineData("""{"result":[]}""", "The Spansh route has no systems.")]
    public void Results_Rejected(string json, string message)
    {
        Assert.False(SpanshFormat.TryParseResults(json, ExpeditionKind.Route, out _, out _, out var error));
        Assert.Equal(message, error);
    }
}
