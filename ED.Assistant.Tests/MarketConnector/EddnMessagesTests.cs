using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDDN messages from CAPI data, built with EDMC's filters, names and ordering.</summary>
public sealed class EddnMessagesTests
{
    private static readonly StationContext Station = new("Jameson", "Shinrarta Dezhra", "Jameson Memorial", CapiSamples.MarketId,
        Galaxy.Live, Horizons: true, Odyssey: true, new DateTimeOffset(2026, 12, 4, 16, 30, 5, TimeSpan.FromHours(2)));

    private static JsonObject Market => JsonNode.Parse(CapiSamples.Market)!.AsObject();
    private static JsonObject Shipyard => JsonNode.Parse(CapiSamples.Shipyard)!.AsObject();

    private static string[] Strings(JsonNode? array) => array!.AsArray().Select(n => (string)n!).ToArray();

    [Fact]
    public void Commodity_HasTheCapiHeader_AndTheStation()
    {
        var eddn = EddnMessages.Commodity(Market, Station, "0.2.0")!;

        Assert.Equal("https://eddn.edcd.io/schemas/commodity/3", (string?)eddn["$schemaRef"]);
        Assert.Equal("""{"uploaderID":"Jameson","softwareName":"ED Assistant","softwareVersion":"0.2.0","gameversion":"CAPI-Live-market","gamebuild":""}""",
            eddn["header"]!.ToJsonString());

        var message = eddn["message"]!;
        Assert.Equal("Shinrarta Dezhra", (string?)message["systemName"]);
        Assert.Equal("Jameson Memorial", (string?)message["stationName"]);
        Assert.Equal(CapiSamples.MarketId, (long?)message["marketId"]);
        Assert.Equal("2026-12-04T14:30:05Z", (string?)message["timestamp"]);
        Assert.True((bool?)message["horizons"]);
        Assert.True((bool?)message["odyssey"]);
    }

    [Fact]
    public void Commodity_KeepsMarketableLegalGoods_LowercasedAndSorted()
    {
        var commodities = EddnMessages.Commodity(Market, Station, "0.2.0")!["message"]!["commodities"]!.AsArray();

        // Drones are NonMarketable, Battle Weapons are illegal here
        Assert.Equal(
            """[{"name":"beer","meanPrice":250,"buyPrice":0,"stock":0,"stockBracket":"","sellPrice":300,"demand":5000,"demandBracket":3,"statusFlags":["Rare"]},""" +
            """{"name":"gold","meanPrice":9400,"buyPrice":9000,"stock":1200,"stockBracket":2,"sellPrice":8800,"demand":1,"demandBracket":0}]""",
            commodities.ToJsonString());
    }

    [Fact]
    public void Commodity_EconomiesAndProhibited_AreSortedLists()
    {
        var message = EddnMessages.Commodity(Market, Station, "0.2.0")!["message"]!;

        Assert.Equal("""[{"name":"HighTech","proportion":0.8},{"name":"Industrial","proportion":0.2}]""", message["economies"]!.ToJsonString());
        Assert.Equal(["Battle Weapons", "Imperial Slaves"], Strings(message["prohibited"]));
    }

    [Fact]
    public void Commodity_LeavesOutEmptyLists_AndUnknownFlags()
    {
        var market = JsonNode.Parse("""
            {"id":1,"economies":[],"prohibited":[],"commodities":[
              {"name":"Gold","legality":"","buyPrice":1,"sellPrice":1,"meanPrice":1,"demandBracket":1,"stockBracket":1,"stock":1,"demand":1,"categoryname":"Metals"}]}
            """)!.AsObject();

        var message = EddnMessages.Commodity(market, Station with { Horizons = null, Odyssey = null }, "0.2.0")!["message"]!.AsObject();

        Assert.False(message.ContainsKey("economies"));
        Assert.False(message.ContainsKey("prohibited"));
        Assert.False(message.ContainsKey("horizons"));
        Assert.False(message.ContainsKey("odyssey"));
    }

    [Theory]
    [InlineData("""{"id":1,"commodities":[]}""")]
    [InlineData("""{"id":1}""")]
    [InlineData("""{"id":1,"commodities":[{"name":"Drones","legality":"","buyPrice":1,"sellPrice":1,"meanPrice":1,"demandBracket":0,"stockBracket":0,"stock":1,"demand":0,"categoryname":"NonMarketable"}]}""")]
    public void Commodity_NothingToTrade_IsNoMessage(string json)
    {
        Assert.Null(EddnMessages.Commodity(JsonNode.Parse(json)!.AsObject(), Station, "0.2.0"));
    }

    [Fact]
    public void Outfitting_KeepsStationModules_InEddnNaming()
    {
        var eddn = EddnMessages.Outfitting(Shipyard, Station with { Galaxy = Galaxy.Legacy }, "0.2.0")!;

        Assert.Equal("https://eddn.edcd.io/schemas/outfitting/2", (string?)eddn["$schemaRef"]);
        Assert.Equal("CAPI-Legacy-shipyard", (string?)eddn["header"]!["gameversion"]);
        // No approach suite, no decals, no pre-order SKUs; ordinal order (capitals first)
        Assert.Equal(
            ["Hpt_pulselaser_fixed_small", "Int_cargorack_size1_class1", "Int_dockingcomputer_standard", "federation_corvette_Armour_grade1"],
            Strings(eddn["message"]!["modules"]));
    }

    [Fact]
    public void Shipyard_ListsShipsForSale_AndUnavailableOnes()
    {
        var eddn = EddnMessages.Shipyard(Shipyard, Station, "0.2.0")!;

        Assert.Equal("https://eddn.edcd.io/schemas/shipyard/2", (string?)eddn["$schemaRef"]);
        Assert.Equal("CAPI-Live-shipyard", (string?)eddn["header"]!["gameversion"]);
        Assert.Equal(["anaconda", "sidewinder", "type9"], Strings(eddn["message"]!["ships"]));
    }

    [Theory]
    [InlineData("""{"id":1}""")]
    [InlineData("""{"id":1,"modules":[],"ships":{"shipyard_list":[],"unavailable_list":[]}}""")]
    public void Shipyard_WithoutStock_IsNoMessage(string json)
    {
        var shipyard = JsonNode.Parse(json)!.AsObject();

        Assert.Null(EddnMessages.Outfitting(shipyard, Station, "0.2.0"));
        Assert.Null(EddnMessages.Shipyard(shipyard, Station, "0.2.0"));
    }
}
