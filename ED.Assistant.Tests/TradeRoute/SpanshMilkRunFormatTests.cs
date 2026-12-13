using ED.Assistant.Plugins.TradeRoute.Routes;
using static ED.Assistant.Tests.TradeRoute.MilkRunSamples;

namespace ED.Assistant.Tests.TradeRoute;

/// <summary>Reading a Spansh milk run: its results link and the results API's reply.</summary>
public sealed class SpanshMilkRunFormatTests
{
    [Theory]
    [InlineData(Link)]
    [InlineData("https://spansh.co.uk/milk-run/results/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E")]
    [InlineData("  www.spansh.co.uk/milk-run/results/175ed2d2-f6c8-11f1-87d7-f1999dc5bb2e?top=10  ")]
    [InlineData("https://spansh.co.uk/api/results/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E")]
    [InlineData("175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E")]
    public void Link_GivesTheJob(string link)
    {
        Assert.True(SpanshMilkRunFormat.TryParseLink(link, out var job));
        Assert.Equal(Job, job);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a link")]
    [InlineData("https://example.com/milk-run/results/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E")]
    [InlineData("https://spansh.co.uk/bodies/search/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E/1")]
    [InlineData("https://spansh.co.uk/plotter/results/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E")]
    [InlineData("https://spansh.co.uk/milk-run/results/")]
    [InlineData("https://spansh.co.uk/milk-run/results/not-a-job")]
    public void OtherText_IsNoMilkRun(string? text) => Assert.False(SpanshMilkRunFormat.TryParseLink(text, out _));

    [Fact]
    public void ResultsUrl_IsTheApiOfTheJob() =>
        Assert.Equal("https://spansh.co.uk/api/results/" + Job, SpanshMilkRunFormat.ResultsUrl(Job));

    [Fact]
    public void Results_GiveTheLoops_InSpanshsOrder_LikeItsPage()
    {
        Assert.Equal(MilkRunReply.Loops, SpanshMilkRunFormat.ParseResults(Utf8(Results), out var loops, out var error));
        Assert.Empty(error);
        Assert.Equal(2, loops.Count);

        // "Loop 1: 18,306 Cr per tonne per lap · 9,153 Cr per tonne per hop on average, 32.25 LY a lap"
        var loop = loops[0];
        Assert.Equal((18306, 9153), (loop.Profit, loop.AverageProfit));
        Assert.Equal(32.25, loop.TotalDistance, 2);
        Assert.Equal(2, loop.Hops.Count);

        // Dove Enigma (Colonia) → Bolden's Enterprise (Tir): Silver, 34,269 → 49,038, 14,769 profit, supply 1,132, demand 1,700
        var hop = loop.Hops[0];
        Assert.Equal(new TradeMarket("Dove Enigma", "Colonia", 128844088, 1498, DateTimeOffset.FromUnixTimeSeconds(1797011014)), hop.Source);
        Assert.Equal(("Bolden's Enterprise", "Tir"), (hop.Destination.Station, hop.Destination.System));
        Assert.Equal(("Silver", 34269, 49038, 14769, 1132, 1700), (hop.Commodity, hop.BuyPrice, hop.SellPrice, hop.Profit, hop.Supply, hop.Demand));
        Assert.Equal(16.13, hop.Distance, 2);

        // And back: Agronomic Treatment, 4,929 → 8,466, 3,537 profit, supply 1,854, demand 36
        var back = loop.Hops[1];
        Assert.Equal(("Bolden's Enterprise", "Dove Enigma"), (back.Source.Station, back.Destination.Station));
        Assert.Equal(("Agronomic Treatment", 4929, 8466, 3537, 1854, 36), (back.Commodity, back.BuyPrice, back.SellPrice, back.Profit, back.Supply, back.Demand));

        Assert.Equal((17566, "Bascom's Pride", "Palladium"), (loops[1].Profit, loops[1].Hops[0].Destination.Station, loops[1].Hops[1].Commodity));
    }

    [Fact]
    public void QueuedJob_IsPending() =>
        Assert.Equal(MilkRunReply.Pending, SpanshMilkRunFormat.ParseResults(Utf8(Queued), out _, out _));

    [Theory]
    [InlineData("""{"error":"No stations found"}""", "No stations found")]
    [InlineData("""{"state":"completed","status":"error"}""", "couldn't run")]
    [InlineData("""{"state":"completed","status":"ok","result":[{"system":"Sol"}]}""", "isn't a milk run")]
    [InlineData("""{"state":"completed","status":"ok"}""", "isn't a milk run")]
    [InlineData("[1,2]", "isn't a milk run")]
    [InlineData("{not json", "can't be read")]
    public void Failures_AreSaidPlainly(string json, string message)
    {
        Assert.Equal(MilkRunReply.Error, SpanshMilkRunFormat.ParseResults(Utf8(json), out var loops, out var error));
        Assert.Empty(loops);
        Assert.Contains(message, error);
    }

    [Fact]
    public void BrokenHopsAndEmptyLoops_AreDropped_MissingTotalsWorkedOut()
    {
        const string json = """
            {"state":"completed","status":"ok","result":{"loops":[
              {"hops":[]},
              {"hops":[{"commodity":{"name":"Gold"},"source":{"station":"A"},"destination":{"station":"B","system":"Y"}}]},
              {"hops":[
                {"distance":10,"commodity":{"name":"Gold","source_commodity":{"buy_price":100,"supply":5},"destination_commodity":{"sell_price":250,"demand":7}},
                 "source":{"station":"A","system":"X"},"destination":{"station":"B","system":"Y"}},
                {"distance":10.5,"commodity":{"name":"Tea","profit":50},"source":{"station":"B","system":"Y"},"destination":{"station":"A","system":"X"}}]}
            ]}}
            """;

        Assert.Equal(MilkRunReply.Loops, SpanshMilkRunFormat.ParseResults(Utf8(json), out var loops, out _));

        var loop = Assert.Single(loops);
        Assert.Equal((200, 100, 20.5), (loop.Profit, loop.AverageProfit, loop.TotalDistance));
        Assert.Equal((150, 5, 7), (loop.Hops[0].Profit, loop.Hops[0].Supply, loop.Hops[0].Demand));
        Assert.Null(loop.Hops[0].Source.PricesUpdated);
    }
}
