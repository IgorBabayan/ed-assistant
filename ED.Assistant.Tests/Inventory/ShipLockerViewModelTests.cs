using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.ViewModels.Inventory;
using ED.Assistant.Presentation.ViewModels.ShipLocker;

namespace ED.Assistant.Tests.Inventory;

public sealed class ShipLockerViewModelTests
{
    private readonly FakeFavorites _favorites = new();

    private static ShipLockerEvent Locker() => new()
    {
        Items = [new MaterialItem { Name = "biochemicalagent", NameLocalised = "Biochemical Agent", Count = 3 }],
        Components =
        [
            new MaterialItem { Name = "graphene", NameLocalised = "Graphene", Count = 200 },
            // The same item again, owned by a mission: one row with the total
            new MaterialItem { Name = "graphene", NameLocalised = "Graphene", Count = 40, MissionId = 7 }
        ],
        Consumables = [new MaterialItem { Name = "healthpack", NameLocalised = "Medkit", Count = 150 }],
        Data = [new MaterialItem { Name = "accidentlogs", NameLocalised = "Accident Logs", Count = 17 }]
    };

    private ShipLockerViewModel CreateViewModel() =>
        new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), _favorites);

    [Fact]
    public void Apply_MergesTheSameItemIntoOneRow()
    {
        using var vm = CreateViewModel();

        vm.Apply(Locker());

        var graphene = Assert.Single(vm.FilteredItems, x => x.Name == "Graphene");
        Assert.Equal(240, graphene.Count);
        Assert.Equal(StockLevel.High, graphene.StockLevel);
    }

    [Fact]
    public void Apply_FillsTheStatTiles()
    {
        using var vm = CreateViewModel();

        vm.Apply(Locker());

        Assert.Equal(410, vm.TotalCount);
        Assert.Equal(240, vm.ComponentsCount);
        Assert.Equal(150, vm.ConsumablesCount);
        Assert.Equal(17, vm.DataCount);
        Assert.Equal(3, vm.ItemsCount);
        Assert.Equal(2, vm.LowStockCount); // biochemical agent 1%, accident logs 5%
    }

    [Fact]
    public void StockCheckBoxes_FilterByLevel()
    {
        using var vm = CreateViewModel();
        vm.Apply(Locker());

        Assert.Equal(2, vm.StockFilters.Single(f => f.Key == nameof(StockLevel.Low)).Count);
        Assert.Equal(1, vm.StockFilters.Single(f => f.Key == nameof(StockLevel.Medium)).Count);
        Assert.Equal(1, vm.StockFilters.Single(f => f.Key == nameof(StockLevel.High)).Count);

        vm.StockFilters.Single(f => f.Key == nameof(StockLevel.Low)).IsChecked = false;

        Assert.Equal(new[] { "Graphene", "Medkit" }, vm.FilteredItems.Select(x => x.Name));
    }

    [Fact]
    public void ShowLowStock_KeepsOnlyTheLowCheckBox()
    {
        using var vm = CreateViewModel();
        vm.Apply(Locker());

        vm.ShowLowStockCommand.Execute(null);

        Assert.Equal(new[] { "Accident Logs", "Biochemical Agent" }, vm.FilteredItems.Select(x => x.Name));
        Assert.True(vm.StockFilters.Single(f => f.Key == nameof(StockLevel.Low)).IsChecked);
        Assert.False(vm.StockFilters.Single(f => f.Key == nameof(StockLevel.High)).IsChecked);
    }

    [Fact]
    public void SelectCategory_Data()
    {
        using var vm = CreateViewModel();
        vm.Apply(Locker());

        vm.SelectCategoryCommand.Execute(InventoryCategories.Data);

        Assert.Equal(new[] { "Accident Logs" }, vm.FilteredItems.Select(x => x.Name));
        Assert.True(vm.CategoryFilters.Single(c => c.Key == InventoryCategories.Data).IsSelected);
    }

    [Fact]
    public void Favorites_UseTheirOwnKeys()
    {
        using var vm = CreateViewModel();
        vm.Apply(Locker());

        vm.FilteredItems.Single(x => x.Name == "Graphene").IsFavorite = true;

        Assert.Contains("ship-locker:graphene", _favorites.Keys);
    }
}
