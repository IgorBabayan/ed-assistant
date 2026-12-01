using ED.Assistant.Presentation.Helpers.Inventory;
using ED.Assistant.Presentation.ViewModels.Inventory;

namespace ED.Assistant.Tests.Inventory;

public sealed class InventoryQueryTests
{
    private readonly InventoryItemViewModel[] _items =
    [
        new() { Name = "Cadmium", Category = InventoryCategories.Raw, Grade = 3, Count = 124 },
        new() { Name = "Antimony", Category = InventoryCategories.Raw, Grade = 4, Count = 135, IsFavorite = true },
        new() { Name = "Basic Conductors", Category = InventoryCategories.Manufactured, Grade = 1, Count = 23 },
        new() { Name = "Atypical Encryption Archives", Category = InventoryCategories.Encoded, Grade = 4, Count = 150 }
    ];

    private static string[] Names(IEnumerable<InventoryItemViewModel> items) => items.Select(x => x.Name).ToArray();

    [Fact]
    public void Apply_DefaultsToAllByName()
        => Assert.Equal(new[] { "Antimony", "Atypical Encryption Archives", "Basic Conductors", "Cadmium" },
            Names(InventoryQuery.Apply(_items, null, InventoryCategories.All, InventorySort.Name)));

    [Fact]
    public void Apply_SearchIgnoresCaseAndSpaces()
        => Assert.Equal(new[] { "Basic Conductors" },
            Names(InventoryQuery.Apply(_items, "  conduct ", InventoryCategories.All, InventorySort.Name)));

    [Fact]
    public void Apply_FiltersTheType()
        => Assert.Equal(new[] { "Antimony", "Cadmium" },
            Names(InventoryQuery.Apply(_items, "", InventoryCategories.Raw, InventorySort.Name)));

    [Fact]
    public void Apply_ExtraFilter()
        => Assert.Equal(new[] { "Antimony", "Atypical Encryption Archives" },
            Names(InventoryQuery.Apply(_items, null, InventoryCategories.All, InventorySort.Name, x => x.Grade == 4)));

    [Theory]
    [InlineData(InventorySort.Amount, new[] { "Atypical Encryption Archives", "Antimony", "Cadmium", "Basic Conductors" })]
    [InlineData(InventorySort.Grade, new[] { "Antimony", "Atypical Encryption Archives", "Cadmium", "Basic Conductors" })]
    [InlineData(InventorySort.Type, new[] { "Atypical Encryption Archives", "Basic Conductors", "Antimony", "Cadmium" })]
    [InlineData(InventorySort.Favorites, new[] { "Antimony", "Atypical Encryption Archives", "Basic Conductors", "Cadmium" })]
    public void Sort(string sort, string[] expected)
        => Assert.Equal(expected, Names(InventoryQuery.Sort(_items, sort)));

    [Fact]
    public void Total_PerTypeAndAll()
    {
        Assert.Equal(259, InventoryQuery.Total(_items, InventoryCategories.Raw));
        Assert.Equal(432, InventoryQuery.Total(_items));
        Assert.Equal(0, InventoryQuery.Total(_items, InventoryCategories.Data));
    }
}
