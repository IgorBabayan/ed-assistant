using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Engineering;

/// <summary>What the shopping list needs, what's missing, and how to trade for it.</summary>
public sealed class EngineeringPlannerTests
{
    private static MaterialInventory Have(params (string Name, ushort Count)[] items) =>
        MaterialInventory.From(new MaterialsEvent { Raw = items.Select(i => new MaterialItem { Name = i.Name, Count = i.Count }).ToArray() });

    private static EngineeringGoal Fsd(int grade, int rolls) => EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", grade, rolls);

    [Fact]
    public void Rolls_MultiplyTheRecipe_AndGoalsAddUp()
    {
        var plan = EngineeringPlanner.Plan([Fsd(5, 3), Fsd(4, 2)], Have(("arsenic", 10), ("manganese", 1)));

        Assert.Equal(3, Need(plan, "arsenic").Needed);
        Assert.True(Need(plan, "arsenic").IsCovered);
        Assert.Equal((2, 1, 1), (Need(plan, "manganese").Needed, Need(plan, "manganese").Have, Need(plan, "manganese").Missing));
        Assert.Equal(3, Need(plan, "dataminedwake").Missing);
        Assert.False(plan.IsReady);
    }

    [Fact]
    public void MissingComeFirst()
    {
        var plan = EngineeringPlanner.Plan([Fsd(5, 1)], Have(("arsenic", 10)));

        Assert.Equal(new[] { false, false, true }, plan.Needs.Select(n => n.IsCovered));
        Assert.Equal("arsenic", plan.Needs[^1].Material.Symbol);
    }

    [Fact]
    public void Surplus_IsTradedForWhatsMissing_KeepingWhatTheListNeeds()
    {
        // Grade 4 needs 1 manganese per roll; the cadmium isn't on the list, so it can be traded
        var plan = EngineeringPlanner.Plan([Fsd(4, 4)], Have(("cadmium", 5), ("manganese", 1)));

        // 3 manganese missing: 1 cadmium (same family, a grade down) gives 3
        var trade = Assert.Single(plan.Trades);
        Assert.Equal(("cadmium", 1, "manganese", 3), (trade.From.Symbol, trade.Give, trade.To.Symbol, trade.Get));
        Assert.DoesNotContain(plan.StillMissing, n => n.Material.Symbol == "manganese");
        // Encoded and manufactured parts of the recipe have nothing to trade from
        Assert.Contains(plan.StillMissing, n => n.Material.Symbol == "hyperspacetrajectories" && n.Missing == 4);
    }

    [Fact]
    public void EverythingHeld_IsReady_WithNoTrades()
    {
        var plan = EngineeringPlanner.Plan([Fsd(1, 2)],
            MaterialInventory.From(new MaterialsEvent { Encoded = [new MaterialItem { Name = "disruptedwakeechoes", Count = 2 }] }));

        Assert.True(plan.IsReady);
        Assert.Empty(plan.Trades);
        Assert.Empty(plan.StillMissing);
    }

    [Fact]
    public void Experimental_AndUnknownKeys()
    {
        var plan = EngineeringPlanner.Plan(
        [
            EngineeringGoal.ForExperimental("Frame shift drive", "special_fsd_heavy"),
            EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_Removed", 3, 1),
            EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 9, 1)
        ], MaterialInventory.Unknown);

        Assert.Equal(new[] { ("disruptedwakeechoes", 5), ("galvanisingalloys", 3), ("hyperspacetrajectories", 1) },
            plan.Needs.Select(n => (n.Material.Symbol, n.Needed)).OrderBy(n => n.Symbol));
    }

    [Fact]
    public void EmptyList_IsAnEmptyPlan()
    {
        Assert.Same(EngineeringPlan.Empty, EngineeringPlanner.Plan([], Have(("iron", 3))));
        Assert.False(EngineeringPlan.Empty.IsReady);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    [InlineData(9, 5)]
    public void DefaultRolls(int grade, int rolls) => Assert.Equal(rolls, EngineeringGoal.DefaultRolls(grade));

    private static MaterialNeed Need(EngineeringPlan plan, string symbol) => plan.Needs.Single(n => n.Material.Symbol == symbol);
}
