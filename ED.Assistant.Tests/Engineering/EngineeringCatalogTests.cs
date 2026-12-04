using ED.Assistant.Domain.Engineering;
using ED.Assistant.Presentation.Helpers.Inventory;

namespace ED.Assistant.Tests.Engineering;

/// <summary>The generated ship engineering data is complete and agrees with the rest of the app.</summary>
public sealed class EngineeringCatalogTests
{
    [Fact]
    public void Materials_AreTheTradersTables()
    {
        Assert.Equal(28, EngineeringMaterials.All.Count(m => m.Type == MaterialType.Raw));
        Assert.Equal(50, EngineeringMaterials.All.Count(m => m.Type == MaterialType.Manufactured));
        Assert.Equal(30, EngineeringMaterials.All.Count(m => m.Type == MaterialType.Encoded));
        Assert.Equal(EngineeringMaterials.All.Count, EngineeringMaterials.All.Select(m => m.Symbol).Distinct().Count());

        // Seven raw families of grades 1-4, ten manufactured and six encoded of grades 1-5
        Assert.All(EngineeringMaterials.All.GroupBy(m => m.Family), family =>
            Assert.Equal(Enumerable.Range(1, family.First().Type == MaterialType.Raw ? 4 : 5), family.Select(m => m.Grade)));
    }

    [Fact]
    public void MaterialGrades_MatchTheMaterialsPage()
        => Assert.All(EngineeringMaterials.All, m => Assert.Equal(MaterialCatalog.GetGrade(m.Symbol), m.Grade));

    [Fact]
    public void Materials_AreFoundBySymbol_IgnoringCase()
    {
        var material = EngineeringMaterials.Find("FedCoreComposites")!;

        Assert.Equal(("Core Dynamics Composites", MaterialType.Manufactured, "Composite", 5),
            (material.Name, material.Type, material.Family, material.Grade));
        Assert.Null(EngineeringMaterials.Find("guardian_powercell"));
        Assert.Equal("guardian_powercell", EngineeringMaterials.NameOf("guardian_powercell"));
    }

    [Fact]
    public void EveryModuleKey_AndEveryIngredient_Resolves()
    {
        Assert.True(EngineeringCatalog.Modules.Count >= 40);
        Assert.Equal(EngineeringCatalog.Modules.OrderBy(m => m.Name, StringComparer.Ordinal).Select(m => m.Name),
            EngineeringCatalog.Modules.Select(m => m.Name));

        foreach (var module in EngineeringCatalog.Modules)
        {
            Assert.NotEmpty(module.BlueprintKeys);
            foreach (var key in module.BlueprintKeys)
            {
                var blueprint = EngineeringCatalog.FindBlueprint(key);
                Assert.NotNull(blueprint);
                Assert.InRange(blueprint.MaxGrade, 1, 5);
                Assert.All(blueprint.Grades, recipe => Assert.All(recipe, Known));
            }

            foreach (var key in module.ExperimentalKeys)
                Assert.All(Assert.IsType<Experimental>(EngineeringCatalog.FindExperimental(key)).Ingredients, Known);
        }

        static void Known(Ingredient ingredient)
        {
            Assert.NotNull(EngineeringMaterials.Find(ingredient.Symbol));
            Assert.InRange(ingredient.Count, 1, 20);
        }
    }

    [Fact]
    public void FsdIncreasedRange_HasTheGamesRecipes()
    {
        var module = EngineeringCatalog.FindModule("Frame shift drive")!;
        Assert.Contains("FSD_LongRange", module.BlueprintKeys);
        Assert.Contains("special_fsd_heavy", module.ExperimentalKeys);

        var range = EngineeringCatalog.FindBlueprint("FSD_LongRange")!;
        Assert.Equal("Increased range", range.Name);
        Assert.Equal(5, range.MaxGrade);
        Assert.Equal(new Ingredient[] { new("disruptedwakeechoes", 1) }, range.Recipe(1));
        Assert.Equal(new Ingredient[] { new("arsenic", 1), new("chemicalmanipulators", 1), new("dataminedwake", 1) }, range.Recipe(5));

        Assert.Equal("Mass Manager", EngineeringCatalog.FindExperimental("special_fsd_heavy")!.Name);
    }

    [Fact]
    public void LegacyAndPreEngineeredEffects_AreLeftOut()
    {
        Assert.Null(EngineeringCatalog.FindBlueprint("CargoRack_IncreasedCapacity"));
        Assert.Null(EngineeringCatalog.FindExperimental("special_super_penetrator"));
        Assert.Null(EngineeringCatalog.FindModule("Cargo rack"));
        Assert.Null(EngineeringCatalog.FindBlueprint(null));
    }
}
