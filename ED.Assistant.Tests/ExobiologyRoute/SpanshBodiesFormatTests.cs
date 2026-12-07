using System.Text.Json;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using static ED.Assistant.Tests.ExobiologyRoute.BioSamples;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>Reading a Spansh body search: its link, its API replies and its CSV export.</summary>
public sealed class SpanshBodiesFormatTests
{
    [Theory]
    [InlineData("https://www.spansh.co.uk/bodies/search/4A293662-F24F-11F1-883C-F6240FB37C24/1")]
    [InlineData("https://spansh.co.uk/bodies/search/4A293662-F24F-11F1-883C-F6240FB37C24")]
    [InlineData("spansh.co.uk/bodies/search/4A293662-F24F-11F1-883C-F6240FB37C24/7")]
    [InlineData("https://spansh.co.uk/api/bodies/search/recall/4A293662-F24F-11F1-883C-F6240FB37C24")]
    [InlineData("  4A293662-F24F-11F1-883C-F6240FB37C24  ")]
    public void Link_GivesTheSavedSearch(string link)
    {
        Assert.True(SpanshBodiesFormat.TryParseLink(link, out var reference));
        Assert.Equal(Reference, reference);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://example.com/bodies/search/4A293662-F24F-11F1-883C-F6240FB37C24/1")]
    [InlineData("https://spansh.co.uk/riches/results/4A293662-F24F-11F1-883C-F6240FB37C24")]
    [InlineData("https://spansh.co.uk/bodies/search")]
    [InlineData("https://spansh.co.uk/body/432359432005953017")]
    [InlineData("not a link")]
    public void OtherLinks_AreRefused(string? link) => Assert.False(SpanshBodiesFormat.TryParseLink(link, out _));

    [Fact]
    public void Recall_GivesTheSearch_TheCount_AndTheFirstPlanets()
    {
        Assert.True(SpanshBodiesFormat.TryParseRecall(Utf8(Recall(10000, Collected, NotCollected)), out var search, out var count, out var first, out var error));

        Assert.Empty(error);
        Assert.Equal(10000, count);
        Assert.Equal("Wregoe FY-S b58-8", JsonDocument.Parse(search).RootElement.GetProperty("reference_system").GetString());
        Assert.Equal(new[]
        {
            new BioPlanet("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", 2, IsCollected: true),
            new BioPlanet("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", 2, IsCollected: false)
        }, first);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"result":[]}""")]
    [InlineData("[1,2]")]
    [InlineData("not json")]
    public void Recall_WithoutASearch_IsAnError(string json)
    {
        Assert.False(SpanshBodiesFormat.TryParseRecall(Utf8(json), out _, out _, out var first, out var error));
        Assert.Empty(first);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Page_ReadsSignals_AndGenusesAsSampled()
    {
        var planets = SpanshBodiesFormat.ParsePage(Utf8(Page(3,
            NotCollected,
            """{"name":"Lone 1","genuses":[]}""",
            """{"name":"","system_name":"Nameless"}""",
            "42")));

        Assert.Equal(new[]
        {
            new BioPlanet("Wregoe DD-T b58-6", "Wregoe DD-T b58-6 A 1", 2, false),
            // An empty genus list is no sample; a body without a system keeps its own name there
            new BioPlanet("Lone 1", "Lone 1", 0, false)
        }, planets);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"results":{}}""")]
    [InlineData("broken")]
    public void Page_WithoutResults_IsEmpty(string json) => Assert.Empty(SpanshBodiesFormat.ParsePage(Utf8(json)));

    [Fact]
    public void PageRequest_IsTheSavedSearch_WithItsPageAndSize()
    {
        var request = JsonDocument.Parse(SpanshBodiesFormat.PageRequest(Search, 3, 500)).RootElement;

        Assert.Equal((3, 500), (request.GetProperty("page").GetInt32(), request.GetProperty("size").GetInt32()));
        Assert.Equal("Wregoe FY-S b58-8", request.GetProperty("reference_system").GetString());
        Assert.Equal("Biological", request.GetProperty("filters").GetProperty("signals")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Csv_AsSpanshExportsIt_HasNoSampleInfo()
    {
        // What "Download as CSV" on a body search gives: the columns on screen, no signals or genuses
        const string csv = "﻿\"System Name\",\"Name\",\"Gravity\",\"Distance to Arrival (LS)\",\"Distance (LY)\",\"Subtype\",\"Surface Temperature (K)\",\"Type\"\r\n" +
                           "\"Wregoe FY-S b58-4\",\"Wregoe FY-S b58-4 C 1\",\"0.352\",\"234797.8\",\"12.5\",\"High metal content world\",\"185.8\",\"Planet\"\r\n" +
                           "\"Wregoe BJ-X c28-4\",\"Wregoe BJ-X c28-4 A 1\",\"0.373\",\"259.4\",\"33.0\",\"High metal content world\",\"194.2\",\"Planet\"\r\n" +
                           "\"Wregoe BJ-X c28-4\",\"Wregoe BJ-X c28-4 A 1\",\"0.373\",\"259.4\",\"33.0\",\"High metal content world\",\"194.2\",\"Planet\"\r\n";

        Assert.True(SpanshBodiesFormat.TryParseCsv(csv, out var planets, out var knowsCollected, out _));

        Assert.False(knowsCollected);
        Assert.Equal(new[]
        {
            new BioPlanet("Wregoe FY-S b58-4", "Wregoe FY-S b58-4 C 1", 0, false),
            new BioPlanet("Wregoe BJ-X c28-4", "Wregoe BJ-X c28-4 A 1", 0, false)
        }, planets);
    }

    [Fact]
    public void Csv_WithSignalsAndGenuses_KnowsTheSampledPlanets()
    {
        const string csv = "System Name,Name,Biological Signals,Genuses\n" +
                           "Wregoe FY-S b58-4,Wregoe FY-S b58-4 C 1,2,\"Bacterial, Stratum\"\n" +
                           "Wregoe DD-T b58-6,Wregoe DD-T b58-6 A 1,2,\n" +
                           "Wregoe DD-T b58-6,Wregoe DD-T b58-6 A 2,3,[]\n";

        Assert.True(SpanshBodiesFormat.TryParseCsv(csv, out var planets, out var knowsCollected, out _));

        Assert.True(knowsCollected);
        Assert.Equal(new[] { true, false, false }, planets.Select(p => p.IsCollected));
        Assert.Equal(new[] { 2, 2, 3 }, planets.Select(p => p.BiologicalSignals));
    }

    [Theory]
    [InlineData("", "The file is empty.")]
    [InlineData("Name,Subtype\nSol 3,Earth-like world\n", "\"System Name\"")]
    [InlineData("System Name,Subtype\nSol,Star\n", "\"Name\"")]
    [InlineData("System Name,Name\n,\n", "no planets")]
    public void Csv_Errors(string csv, string message)
    {
        Assert.False(SpanshBodiesFormat.TryParseCsv(csv, out var planets, out _, out var error));
        Assert.Empty(planets);
        Assert.Contains(message, error);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("3", 3)]
    [InlineData("-1", 0)]
    [InlineData("Biological: 2; Human: 5", 2)]
    [InlineData("Human: 5; Biological: 4", 4)]
    [InlineData("Biological (6)", 6)]
    [InlineData("""[{"count":5,"name":"Human"},{"count":2,"name":"Biological"}]""", 2)]
    [InlineData("Geological: 3", 0)]
    public void Signals_CountTheBiologicalOnes(string cell, int count) => Assert.Equal(count, SpanshBodiesFormat.ParseSignals(cell));

    [Theory]
    [InlineData("", false)]
    [InlineData("[]", false)]
    [InlineData("null", false)]
    [InlineData("None", false)]
    [InlineData("0", false)]
    [InlineData("Bacterial", true)]
    [InlineData("""[{"name":"Stratum"}]""", true)]
    public void Genuses_AnyMeansSampled(string cell, bool collected) => Assert.Equal(collected, SpanshBodiesFormat.ParseGenuses(cell));

    [Fact]
    public void Route_CountsSampledPlanets_AndSystems()
    {
        var route = new BioRoute("r", "s", DateTime.UtcNow,
        [
            new BioPlanet("A", "A 1", 2, true),
            new BioPlanet("A", "A 2", 3, false),
            new BioPlanet("b", "b 1", 1, false)
        ], knowsCollected: true);

        Assert.Equal((1, 2, 2), (route.CollectedCount, route.NotCollectedCount, route.SystemCount));
    }
}
