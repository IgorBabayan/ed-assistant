using System.Text;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Presentation.Helpers.Colonisation;

namespace ED.Assistant.Tests.Colonisation;

/// <summary>Market.json against a construction site: what the market sells of what the site still needs.</summary>
public sealed class ColonisationMarketTests
{
    internal const string MarketJson = """
        {"timestamp":"2026-12-04T18:30:00Z","event":"Market","MarketID":128016640,"StationName":"Abraham Lincoln","StationType":"Orbis","StarSystem":"Sol",
         "Items":[
          {"id":128049166,"Name":"$water_name;","Name_Localised":"Water","Category":"$MARKET_category_chemicals;","BuyPrice":200,"SellPrice":150,"Stock":50,"Demand":0},
          {"id":128049176,"Name":"$aluminium_name;","Name_Localised":"Aluminium","BuyPrice":300,"SellPrice":280,"Stock":1000,"Demand":0},
          {"id":128049177,"Name":"$steel_name;","Name_Localised":"Steel","BuyPrice":400,"SellPrice":380,"Stock":5000,"Demand":0},
          {"id":128049202,"Name":"$gold_name;","Name_Localised":"Gold","BuyPrice":9000,"SellPrice":8800,"Stock":10,"Demand":0},
          {"id":128049203,"Name":"$titanium_name;","Name_Localised":"Titanium","BuyPrice":0,"SellPrice":1200,"Stock":0,"Demand":400}
         ]}
        """;

    internal static StationMarket Market(string json = MarketJson)
    {
        Assert.True(StationMarket.TryParse(Encoding.UTF8.GetBytes(json), out var market));
        return market;
    }

    private static async Task<ConstructionProject> Project() =>
        (await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot)).Colonisation.Current!;

    [Fact]
    public void MarketJson_IsRead()
    {
        var market = Market();

        Assert.Equal(128016640, market.MarketId);
        Assert.Equal("Abraham Lincoln", market.StationName);
        Assert.Equal("Sol", market.StarSystem);
        Assert.Equal(new DateTime(2026, 12, 4, 18, 30, 0, DateTimeKind.Utc), market.Timestamp);
        Assert.Equal(5, market.Commodities.Count);
        Assert.Equal(new MarketCommodity("aluminium", "Aluminium", 1000, 300), market.Commodities[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"event":"Market"}""")]   // no MarketID
    [InlineData("[]")]
    public void BrokenMarketJson_IsNotRead(string json) =>
        Assert.False(StationMarket.TryParse(Encoding.UTF8.GetBytes(json), out _));

    [Fact]
    public void ByteOrderMark_IsSkipped() =>
        Assert.True(StationMarket.TryParse([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(MarketJson)], out _));

    [Fact]
    public async Task Shopping_ListsWhatIsNeededAndInStock_MostNeededFirst()
    {
        var shopping = ConstructionShopping.For(await Project(), Market(), 720);

        Assert.Equal(new[] { "aluminium", "water" }, shopping.Matches.Select(m => m.Key));
        Assert.Equal(new MarketMatch("aluminium", "Aluminium", 400, 1000, 300, 400), shopping.Matches[0]);
        Assert.Equal(50, shopping.Matches[1].Buy);   // only 50 t in stock
        Assert.Equal(450, shopping.HoldTons);
        Assert.Equal(400 * 300 + 50 * 200, shopping.HoldCost);
    }

    [Fact]
    public async Task Shopping_FillsOneHold()
    {
        var shopping = ConstructionShopping.For(await Project(), Market(), 300);

        Assert.Equal(300, shopping.HoldTons);
        Assert.Equal(300 * 300, shopping.HoldCost);
        Assert.Equal(2, shopping.Matches.Count);   // the list still shows everything on sale
    }

    [Fact]
    public async Task TheSitesOwnDepot_SellsNothing()
    {
        var depot = Market(MarketJson.Replace("128016640", ColonisationTests.Site.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Empty(ConstructionShopping.For(await Project(), depot, 720).Matches);
    }

    [Fact]
    public async Task Detail_ShowsTheMarket()
    {
        var detail = ProjectDetail.From(await Project(), 720, Market());

        Assert.True(detail.HasMarket);
        Assert.Equal("Abraham Lincoln · Sol", detail.MarketTitle);
        Assert.Equal("Sells 2 of the 2 commodities still needed · a hold here: 450 t for 130,000 cr", detail.MarketSummary);
        Assert.Equal(new MarketRow("Aluminium", "1,000 t in stock", "300 cr", "Buy 400 t"), detail.MarketRows[0]);
    }

    [Fact]
    public async Task Detail_WithoutAMarket_OrAHold()
    {
        Assert.False(ProjectDetail.From(await Project(), 720).HasMarket);

        var noHold = ProjectDetail.From(await Project(), 0, Market());
        Assert.Equal("Sells 2 of the 2 commodities still needed.", noHold.MarketSummary);

        var nothing = ProjectDetail.From(await Project(), 720, Market(MarketJson.Replace("$aluminium_name;", "$x;").Replace("$water_name;", "$y;")));
        Assert.Equal("Sells none of the commodities still needed.", nothing.MarketSummary);
        Assert.Empty(nothing.MarketRows);
    }

    [Theory]
    [InlineData(36_000, "36,000 cr")]
    [InlineData(1_900_000, "1.9 M cr")]
    public void Credits(long credits, string text) => Assert.Equal(text, ProjectDetail.Credits(credits));
}
