using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.ViewModels.Inventory;
using ED.Assistant.Presentation.ViewModels.Material;

namespace ED.Assistant.Tests.Inventory;

public sealed class MaterialViewModelTests
{
    private readonly FakeFavorites _favorites = new();

    private static MaterialsEvent Materials() => new()
    {
        Raw =
        [
            new MaterialItem { Name = "antimony", Count = 75 },
            new MaterialItem { Name = "carbon", Count = 290 }
        ],
        Manufactured = [new MaterialItem { Name = "basicconductors", NameLocalised = "Basic Conductors", Count = 23 }],
        Encoded = [new MaterialItem { Name = "encryptionarchives", NameLocalised = "Atypical Encryption Archives", Count = 150 }]
    };

    private MaterialViewModel CreateViewModel() =>
        new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), _favorites);

    [Fact]
    public void Apply_FillsTheStatTiles()
    {
        using var vm = CreateViewModel();

        vm.Apply(Materials());

        Assert.Equal(365, vm.RawCount);
        Assert.Equal(23, vm.ManufacturedCount);
        Assert.Equal(150, vm.EncodedCount);
        Assert.Equal(538, vm.TotalCount);
        // Caps: antimony G4 150, carbon G1 300, basic conductors G1 300, encryption archives G4 150
        Assert.Equal(900, vm.CapacityTotal);
        Assert.Equal("538 / 900", vm.CapacityText);
        Assert.Equal("59%", vm.CapacityPercentText);
        Assert.False(vm.HasNoResults);
    }

    [Fact]
    public void Apply_CountsTheFilterColumn()
    {
        using var vm = CreateViewModel();

        vm.Apply(Materials());

        Assert.Equal(538, vm.CategoryFilters.Single(c => c.Key == InventoryCategories.All).Count);
        Assert.Equal(365, vm.CategoryFilters.Single(c => c.Key == InventoryCategories.Raw).Count);
        Assert.Equal(313, vm.GradeFilters.Single(g => g.Key == "1").Count);
        Assert.Equal(225, vm.GradeFilters.Single(g => g.Key == "4").Count);
        Assert.Equal(0, vm.GradeFilters.Single(g => g.Key == "5").Count);
    }

    [Fact]
    public void Rows_HaveGradesAndNames()
    {
        using var vm = CreateViewModel();

        vm.Apply(Materials());

        var antimony = vm.FilteredMaterials.Single(x => x.Name == "Antimony");
        Assert.Equal(4, antimony.Grade);
        Assert.Equal("75 / 150", antimony.StockText);
        Assert.Equal("material:antimony", antimony.Key);
        Assert.Equal(new[] { "Antimony", "Atypical Encryption Archives", "Basic Conductors", "Carbon" },
            vm.FilteredMaterials.Select(x => x.Name));
    }

    [Fact]
    public void SelectCategory_FiltersAndMarksTheFilter()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        vm.SelectCategoryCommand.Execute(InventoryCategories.Encoded);

        Assert.Equal(InventoryCategories.Encoded, vm.SelectedCategory);
        Assert.Equal(new[] { "Atypical Encryption Archives" }, vm.FilteredMaterials.Select(x => x.Name));
        Assert.True(vm.CategoryFilters.Single(c => c.Key == InventoryCategories.Encoded).IsSelected);
        Assert.False(vm.CategoryFilters.Single(c => c.Key == InventoryCategories.All).IsSelected);

        vm.SelectCategoryCommand.Execute("Nonsense");

        Assert.Equal(InventoryCategories.All, vm.SelectedCategory);
    }

    [Fact]
    public void GradeCheckBoxes_HideGrades()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        vm.GradeFilters.Single(g => g.Key == "4").IsChecked = false;

        Assert.Equal(new[] { "Basic Conductors", "Carbon" }, vm.FilteredMaterials.Select(x => x.Name));
    }

    [Fact]
    public void Search_WithoutMatches_ShowsTheEmptyState()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        vm.SearchText = "unobtainium";

        Assert.Empty(vm.FilteredMaterials);
        Assert.True(vm.HasNoResults);
    }

    [Fact]
    public void SortBy_ColumnHeaders()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        vm.SortByCommand.Execute(InventorySort.Amount);

        Assert.True(vm.IsSortedByAmount);
        Assert.False(vm.IsSortedByName);
        Assert.Equal("Carbon", vm.FilteredMaterials[0].Name);

        vm.SortByCommand.Execute("Unknown");

        Assert.Equal(InventorySort.Amount, vm.SelectedSort);
    }

    [Fact]
    public void Favorites_AreReadAndSaved()
    {
        _favorites.Keys.Add("material:carbon");
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        Assert.True(vm.FilteredMaterials.Single(x => x.Name == "Carbon").IsFavorite);

        vm.FilteredMaterials.Single(x => x.Name == "Antimony").IsFavorite = true;

        Assert.Contains("material:antimony", _favorites.Keys);
    }

    [Fact]
    public void Favorites_SortFirst()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());
        vm.SelectedSort = InventorySort.Favorites;

        vm.FilteredMaterials.Single(x => x.Name == "Carbon").IsFavorite = true;

        Assert.Equal("Carbon", vm.FilteredMaterials[0].Name);
    }

    [Fact]
    public void Apply_Null_ClearsTheTable()
    {
        using var vm = CreateViewModel();
        vm.Apply(Materials());

        vm.Apply(null);

        Assert.Empty(vm.FilteredMaterials);
        Assert.Equal(0, vm.TotalCount);
        Assert.Equal("0%", vm.CapacityPercentText);
    }
}
