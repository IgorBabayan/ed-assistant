using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Tests.Engineering;

/// <summary>Material trader rates and the trades suggested to fill a shopping list.</summary>
public sealed class MaterialTraderTests
{
    private static EngineeringMaterial M(string symbol) => EngineeringMaterials.Find(symbol)!;

    [Theory]
    // Same family: up a grade 6 to 1, down a grade 1 to 3
    [InlineData("iron", "zinc", 6, 1)]
    [InlineData("iron", "selenium", 216, 1)]
    [InlineData("selenium", "iron", 1, 27)]
    [InlineData("pharmaceuticalisolators", "chemicalstorageunits", 1, 81)]
    // Another family: a further 6 to 1, then up or down
    [InlineData("iron", "nickel", 6, 1)]
    [InlineData("iron", "germanium", 36, 1)]
    [InlineData("tin", "germanium", 6, 3)]
    [InlineData("dataminedwake", "legacyfirmware", 6, 81)]
    public void Rate(string from, string to, int give, int get)
        => Assert.Equal((give, get), MaterialTrader.Rate(M(from), M(to)));

    [Theory]
    [InlineData("iron", "iron")]
    [InlineData("iron", "chemicalprocessors")]
    [InlineData("dataminedwake", "militarygradealloys")]
    public void NoTrader_SwapsThese(string from, string to) => Assert.Null(MaterialTrader.Rate(M(from), M(to)));

    [Fact]
    public void Suggest_TradesDownInTheFamilyFirst()
    {
        var missing = new Dictionary<EngineeringMaterial, int> { [M("zinc")] = 5 };
        var surplus = new Dictionary<EngineeringMaterial, int> { [M("iron")] = 200, [M("tin")] = 10, [M("germanium")] = 50 };

        var trade = Assert.Single(MaterialTrader.Suggest(missing, surplus));

        // 1 tin gives 3 zinc: 2 tin for 6 zinc loses nothing; 30 iron or 30 germanium would
        Assert.Equal(("tin", 2, "zinc", 6), (trade.From.Symbol, trade.Give, trade.To.Symbol, trade.Get));
        Assert.Empty(missing);
        Assert.Equal(8, surplus[M("tin")]);
    }

    [Fact]
    public void Suggest_SplitsAcrossSources_AndReportsWhatsLeft()
    {
        var missing = new Dictionary<EngineeringMaterial, int> { [M("selenium")] = 4 };
        var surplus = new Dictionary<EngineeringMaterial, int> { [M("tin")] = 13, [M("polonium")] = 7 };

        var trades = MaterialTrader.Suggest(missing, surplus);

        // 6 tin per selenium (same family, up) beats 6 polonium per selenium (other family, same grade):
        // polonium is worth more, so tin goes first; 13 tin cover 2, then 6 polonium cover 1 more
        Assert.Equal(new[] { ("tin", 12, 2), ("polonium", 6, 1) },
            trades.Select(t => (t.From.Symbol, t.Give, t.Get)));
        Assert.Equal(1, missing[M("selenium")]);
        Assert.Equal((1, 1), (surplus[M("tin")], surplus[M("polonium")]));
    }

    [Fact]
    public void Suggest_RarestFirst_AndNeverAcrossTraders()
    {
        var missing = new Dictionary<EngineeringMaterial, int>
        {
            [M("chemicalprocessors")] = 1,
            [M("chemicalmanipulators")] = 1,
            [M("arsenic")] = 1
        };
        // Only enough for one of the two manufactured trades; encoded can't help raw
        var surplus = new Dictionary<EngineeringMaterial, int> { [M("pharmaceuticalisolators")] = 1, [M("dataminedwake")] = 50 };

        var trade = Assert.Single(MaterialTrader.Suggest(missing, surplus));

        Assert.Equal(("pharmaceuticalisolators", 1, "chemicalmanipulators", 3), (trade.From.Symbol, trade.Give, trade.To.Symbol, trade.Get));
        Assert.Equal(new[] { "arsenic", "chemicalprocessors" }, missing.Keys.Select(m => m.Symbol).Order());
    }
}
