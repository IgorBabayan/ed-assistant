using ED.Assistant.Presentation.Helpers.Inventory;

namespace ED.Assistant.Tests.Inventory;

public sealed class MaterialCatalogTests
{
    [Theory]
    [InlineData("carbon", 1)]
    [InlineData("arsenic", 2)]
    [InlineData("cadmium", 3)]
    [InlineData("antimony", 4)]
    [InlineData("basicconductors", 1)]
    [InlineData("chemicalmanipulators", 4)]
    [InlineData("conductiveceramics", 3)]
    [InlineData("pharmaceuticalisolators", 5)]
    [InlineData("disruptedwakeechoes", 1)]
    [InlineData("encryptionarchives", 4)]
    [InlineData("adaptiveencryptors", 5)]
    [InlineData("Antimony", 4)] // journal symbols are matched case-insensitively
    public void GetGrade_KnownMaterials(string symbol, int grade)
        => Assert.Equal(grade, MaterialCatalog.GetGrade(symbol));

    [Theory]
    [InlineData("graphene")] // Odyssey component
    [InlineData("")]
    [InlineData(null)]
    public void GetGrade_UnknownIsZero(string? symbol)
        => Assert.Equal(0, MaterialCatalog.GetGrade(symbol));

    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 250)]
    [InlineData(3, 200)]
    [InlineData(4, 150)]
    [InlineData(5, 100)]
    public void GetCapacity_ByGrade(int grade, int capacity)
    {
        Assert.Equal(capacity, MaterialCatalog.GetCapacity(MaterialCatalog.Raw, grade));
        Assert.Equal(capacity, MaterialCatalog.GetCapacity(MaterialCatalog.Encoded, grade));
    }

    [Theory]
    [InlineData(MaterialCatalog.Raw, 300)]
    [InlineData(MaterialCatalog.Manufactured, 250)]
    [InlineData(MaterialCatalog.Encoded, 250)]
    [InlineData("Components", 300)]
    public void GetCapacity_WithoutGradeKeepsTheCategoryCap(string category, int capacity)
        => Assert.Equal(capacity, MaterialCatalog.GetCapacity(category, 0));

    [Fact]
    public void Describe_UsesTheGameRarity()
    {
        Assert.Equal("Rare raw element", MaterialCatalog.Describe(MaterialCatalog.Raw, 4));
        Assert.Equal("Very common manufactured component", MaterialCatalog.Describe(MaterialCatalog.Manufactured, 1));
        Assert.Equal("Very rare encoded data", MaterialCatalog.Describe(MaterialCatalog.Encoded, 5));
        Assert.Equal("Encoded data", MaterialCatalog.Describe(MaterialCatalog.Encoded, 0));
    }
}
