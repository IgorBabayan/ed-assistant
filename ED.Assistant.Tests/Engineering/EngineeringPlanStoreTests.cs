using ED.Assistant.Application.Engineering;
using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Tests.Engineering;

/// <summary>The shopping list is kept in engineering.json between runs.</summary>
public sealed class EngineeringPlanStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-engineering-");
    private string FilePath => Path.Combine(_folder.FullName, EngineeringPlanStore.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task SavedList_IsReadBack()
    {
        var goals = new[]
        {
            EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 5, 4),
            EngineeringGoal.ForExperimental("Frame shift drive", "special_fsd_heavy")
        };

        var store = new EngineeringPlanStore(FilePath);
        Assert.Empty(store.Load());
        store.Save(goals);
        Assert.Equal(goals, store.Load());
        await store.Saving;

        Assert.Equal(goals, new EngineeringPlanStore(FilePath).Load());
        Assert.DoesNotContain("\"Experimental\": null", File.ReadAllText(FilePath));
    }

    [Fact]
    public void BrokenFile_IsAnEmptyList()
    {
        File.WriteAllText(FilePath, "{ not json");

        Assert.Empty(new EngineeringPlanStore(FilePath).Load());
    }

    [Fact]
    public void InvalidLines_AreDropped_AndRollsAtLeastOne()
    {
        File.WriteAllText(FilePath, """
            [
              { "Id": "a", "Module": "Frame shift drive", "Blueprint": "FSD_LongRange", "Grade": 3, "Rolls": 0 },
              { "Id": "b", "Module": "Frame shift drive" },
              { "Id": "c", "Module": "Frame shift drive", "Blueprint": "FSD_LongRange", "Grade": 0 },
              null
            ]
            """);

        var goal = Assert.Single(new EngineeringPlanStore(FilePath).Load());

        Assert.Equal(("a", 1), (goal.Id, goal.Rolls));
    }

    [Fact]
    public async Task Save_TellsListeners()
    {
        var store = new EngineeringPlanStore(FilePath);
        var changes = 0;
        ((IEngineeringPlanStore)store).Changed += (_, _) => changes++;

        store.Save([EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 1, 1)]);
        await store.Saving;

        Assert.Equal(1, changes);
    }
}
