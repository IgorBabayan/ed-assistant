using ED.Assistant.Application.Engineering;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.ViewModels.Engineering;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Engineering;

/// <summary>The Engineering page: picking blueprints, the shopping list and what it needs.</summary>
public sealed class EngineeringViewModelTests
{
    private sealed class MemoryStore(params EngineeringGoal[] saved) : IEngineeringPlanStore
    {
        public List<EngineeringGoal> Saved { get; private set; } = [.. saved];
        public int Saves { get; private set; }

        public IReadOnlyList<EngineeringGoal> Load() => Saved;

        public void Save(IReadOnlyList<EngineeringGoal> goals)
        {
            Saved = [.. goals];
            Saves++;
        }
    }

    private readonly MemoryStore _store = new();

    private EngineeringViewModel Create(MemoryStore? store = null) =>
        new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), store ?? _store);

    private static MaterialInventory Have(params (string Name, ushort Count)[] items) =>
        MaterialInventory.From(new MaterialsEvent { Raw = items.Select(i => new MaterialItem { Name = i.Name, Count = i.Count }).ToArray() });

    private static void PickFsdRange(EngineeringViewModel vm, int grade)
    {
        vm.SelectedModule = "Frame shift drive";
        vm.SelectedBlueprint = vm.BlueprintOptions.Single(o => o.Key == "FSD_LongRange");
        vm.SelectedGrade = grade;
    }

    [Fact]
    public void Module_ListsItsBlueprintsAndExperimentals_ByName()
    {
        using var vm = Create();

        vm.SelectedModule = "Frame shift drive";

        Assert.Equal(new[] { "Faster boot sequence", "Increased range", "Shielded" }, vm.BlueprintOptions.Select(o => o.Name));
        Assert.Contains(vm.ExperimentalOptions, o => o.Name == "Mass Manager");
        Assert.True(vm.HasExperimentals);
        Assert.Equal("Faster boot sequence", vm.SelectedBlueprint?.Name);

        vm.SelectedModule = "Fuel scoop";
        Assert.False(vm.HasExperimentals);
        Assert.Null(vm.SelectedExperimental);
    }

    [Fact]
    public void Blueprint_OffersItsGrades_TargetingTheHighest()
    {
        using var vm = Create();

        PickFsdRange(vm, 5);

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, vm.Grades);
        Assert.Equal(5, vm.SelectedGrade);
        Assert.Equal("Add grades 1–5", vm.AddBlueprintText);
        vm.SelectedGrade = 1;
        Assert.Equal("Add grade 1", vm.AddBlueprintText);
    }

    [Fact]
    public void AddBlueprint_AddsEveryGradeUpToTheTarget_WithDefaultRolls_AndSaves()
    {
        using var vm = Create();
        PickFsdRange(vm, 3);

        vm.AddBlueprintCommand.Execute(null);
        vm.SelectedGrade = 5;
        vm.AddBlueprintCommand.Execute(null);   // grades 1-3 are already listed

        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, _store.Saved.Select(g => g.Rolls));
        Assert.Equal(new[] { "Increased range · Grade 1", "Increased range · Grade 5" },
            new[] { vm.Goals[0].Detail, vm.Goals[^1].Detail });
        Assert.True(vm.HasGoals);
        Assert.Equal(2, _store.Saves);
    }

    [Fact]
    public void Rolls_CanBeChanged_ButNotBelowOne()
    {
        using var vm = Create();
        PickFsdRange(vm, 1);
        vm.AddBlueprintCommand.Execute(null);

        vm.IncreaseRollsCommand.Execute(vm.Goals[0]);
        Assert.Equal("×2", vm.Goals[0].RollsText);

        vm.DecreaseRollsCommand.Execute(vm.Goals[0]);
        vm.DecreaseRollsCommand.Execute(vm.Goals[0]);
        Assert.Equal(1, _store.Saved.Single().Rolls);
    }

    [Fact]
    public void Experimental_IsAddedOnce_AndAppliedOnce()
    {
        using var vm = Create();
        vm.SelectedModule = "Frame shift drive";
        vm.SelectedExperimental = vm.ExperimentalOptions.Single(o => o.Key == "special_fsd_heavy");

        vm.AddExperimentalCommand.Execute(null);
        vm.AddExperimentalCommand.Execute(null);
        vm.IncreaseRollsCommand.Execute(vm.Goals[0]);

        var row = Assert.Single(vm.Goals);
        Assert.Equal(("Experimental · Mass Manager", "×1", true), (row.Detail, row.RollsText, row.IsExperimental));
        Assert.Contains(vm.Needs, n => n.Name == "Atypical Disrupted Wake Echoes" && n.Needed == 5);
    }

    [Fact]
    public void Needs_FollowTheMaterialCounts_WithTrades()
    {
        using var vm = Create(new MemoryStore(EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 4, 4)));
        Assert.False(vm.IsInventoryKnown);
        Assert.Equal("3 materials · 3 missing · 0 trades", vm.Summary);

        vm.ApplyInventory(Have(("cadmium", 5), ("manganese", 1)));

        Assert.True(vm.IsInventoryKnown);
        var manganese = vm.Needs.Single(n => n.Symbol == "manganese");
        Assert.Equal(("1 / 4", "3 missing"), (manganese.Amount, manganese.Status));
        var trade = Assert.Single(vm.Trades);
        Assert.Equal(("1 × Cadmium", "3 × Manganese", "Raw trader"), (trade.Give, trade.Get, trade.Trader));
        Assert.True(vm.HasTrades);
        Assert.StartsWith("Still to collect after trading: ", vm.StillMissing);
        Assert.DoesNotContain("Manganese", vm.StillMissing);
        Assert.False(vm.IsReady);
    }

    [Fact]
    public void RemoveAndClear_EmptyTheList()
    {
        var store = new MemoryStore(
            EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 1, 1),
            EngineeringGoal.ForExperimental("Frame shift drive", "special_fsd_heavy"));
        using var vm = Create(store);
        Assert.Equal(2, vm.Goals.Count);

        vm.RemoveGoalCommand.Execute(vm.Goals[0]);
        Assert.Single(vm.Goals);

        vm.ClearGoalsCommand.Execute(null);
        Assert.Empty(vm.Goals);
        Assert.Empty(vm.Needs);
        Assert.False(vm.HasGoals);
        Assert.Equal(string.Empty, vm.Summary);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task Goals_SayWhichEngineerCraftsThem()
    {
        using var vm = Create(new MemoryStore(EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 5, 1)));
        Assert.StartsWith("Engineers: ", vm.Goals[0].Engineers);
        Assert.False(vm.Goals[0].IsEngineerReady);

        var state = await EngineersAndRanksTests.ApplyAsync(EngineersAndRanksTests.EngineersAtLogin);
        vm.ApplyEngineers(state.Engineers);

        Assert.Equal("Ready at Felicity Farseer (Deciat)", vm.Goals[0].Engineers);
        Assert.True(vm.Goals[0].IsEngineerReady);
        Assert.True(vm.Goals[0].HasEngineers);
    }
}
