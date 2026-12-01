using ED.Assistant.Presentation.ViewModels.Inventory;
using Material.Icons;

namespace ED.Assistant.Tests.Inventory;

public sealed class InventoryItemViewModelTests
{
    [Fact]
    public void Stock_UsesTheGradeCap()
    {
        var item = new InventoryItemViewModel { Name = "Antimony", Category = InventoryCategories.Raw, Grade = 4, Count = 75 };

        Assert.Equal(150, item.MaxCapacity);
        Assert.Equal("75 / 150", item.StockText);
        Assert.Equal(50, item.Percent);
        Assert.Equal("50%", item.PercentText);
        Assert.Equal(StockLevel.Medium, item.StockLevel);
        Assert.Equal("G4", item.GradeText);
        Assert.True(item.HasGrade);
        Assert.Equal("Rare raw element", item.Description);
    }

    [Theory]
    [InlineData(0, "0%", StockLevel.Low)]
    [InlineData(1, "< 1%", StockLevel.Low)]
    [InlineData(74, "24%", StockLevel.Low)]
    [InlineData(75, "25%", StockLevel.Medium)]
    [InlineData(225, "75%", StockLevel.Medium)]
    [InlineData(226, "75%", StockLevel.High)]
    [InlineData(300, "100%", StockLevel.High)]
    [InlineData(400, "100%", StockLevel.High)]
    public void PercentAndStockLevel(int count, string text, StockLevel level)
    {
        var item = new InventoryItemViewModel { Category = InventoryCategories.Components, Count = count };

        Assert.Equal(text, item.PercentText);
        Assert.Equal(level, item.StockLevel);
        Assert.InRange(item.Percent, 0, 100);
    }

    [Fact]
    public void WithoutGrade()
    {
        var item = new InventoryItemViewModel { Category = InventoryCategories.Data, Count = 17 };

        Assert.False(item.HasGrade);
        Assert.Equal("—", item.GradeText);
        Assert.Equal(300, item.MaxCapacity);
        Assert.Equal("Data", item.TypeText);
        Assert.Equal(MaterialIconKind.DatabaseOutline, item.IconKind);
    }

    [Theory]
    [InlineData(InventoryCategories.Components, "Component")]
    [InlineData(InventoryCategories.Consumables, "Consumable")]
    [InlineData(InventoryCategories.Items, "Item")]
    [InlineData(InventoryCategories.Manufactured, "Manufactured")]
    public void TypeText_IsSingular(string category, string text)
        => Assert.Equal(text, new InventoryItemViewModel { Category = category }.TypeText);

    [Fact]
    public void Count_NotifiesTheDerivedValues()
    {
        var item = new InventoryItemViewModel { Category = InventoryCategories.Raw, Grade = 1 };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.Count = 30;

        Assert.Contains(nameof(InventoryItemViewModel.StockText), changed);
        Assert.Contains(nameof(InventoryItemViewModel.Percent), changed);
        Assert.Contains(nameof(InventoryItemViewModel.PercentText), changed);
        Assert.Contains(nameof(InventoryItemViewModel.StockLevel), changed);
    }

    [Fact]
    public void Grade_NotifiesTheCap()
    {
        var item = new InventoryItemViewModel { Category = InventoryCategories.Raw };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        item.Grade = 2;

        Assert.Contains(nameof(InventoryItemViewModel.MaxCapacity), changed);
        Assert.Contains(nameof(InventoryItemViewModel.GradeText), changed);
        Assert.Equal(250, item.MaxCapacity);
    }

    [Fact]
    public void IsFavorite_RaisesFavoriteChanged()
    {
        var item = new InventoryItemViewModel { Key = "material:carbon" };
        InventoryItemViewModel? raised = null;
        item.FavoriteChanged += x => raised = x;

        item.IsFavorite = true;

        Assert.Same(item, raised);
    }
}
