using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Engineering;

/// <summary>Material counts follow every change after the login snapshot.</summary>
public sealed class MaterialInventoryTests
{
    private static MaterialInventory Inventory(params (string Name, ushort Count)[] raw) =>
        MaterialInventory.From(new MaterialsEvent
        {
            Raw = raw.Select(r => new MaterialItem { Name = r.Name, Count = r.Count }).ToArray(),
            Manufactured = [new MaterialItem { Name = "chemicalmanipulators", Count = 4 }],
            Encoded = null
        });

    [Fact]
    public void Snapshot_IsKnown_AndCaseInsensitive()
    {
        var inventory = Inventory(("iron", 12), ("arsenic", 3));

        Assert.True(inventory.IsKnown);
        Assert.Equal(12, inventory["Iron"]);
        Assert.Equal(4, inventory["chemicalmanipulators"]);
        Assert.Equal(0, inventory["polonium"]);
        Assert.False(MaterialInventory.Unknown.IsKnown);
    }

    [Fact]
    public void Changes_MakeANewInventory()
    {
        var before = Inventory(("iron", 12));

        var after = before.With(("iron", -5), ("polonium", 2));

        Assert.Equal(12, before["iron"]);
        Assert.Equal((7, 2), (after["iron"], after["polonium"]));
    }

    [Fact]
    public void Counts_StayBetweenZeroAndTheCap()
    {
        var inventory = Inventory(("iron", 298), ("arsenic", 3))
            .With(("iron", 10), ("arsenic", -10), ("polonium", 500), ("guardian_powercell", 400));

        Assert.Equal(300, inventory["iron"]);          // grade 1 cap
        Assert.Equal(0, inventory["arsenic"]);
        Assert.False(inventory.Counts.ContainsKey("arsenic"));
        Assert.Equal(150, inventory["polonium"]);       // grade 4 cap
        Assert.Equal(400, inventory["guardian_powercell"]); // unknown to the traders: not capped here
    }

    [Fact]
    public void NothingToChange_KeepsTheSameInventory()
    {
        var inventory = Inventory(("iron", 12));

        Assert.Same(inventory, inventory.With());
        Assert.Same(inventory, inventory.With(("iron", 0), ("", 3)));
        Assert.Same(MaterialInventory.Unknown, MaterialInventory.Unknown.With(("iron", 3)));
    }

    [Theory]
    [InlineData(1, 300)]
    [InlineData(3, 200)]
    [InlineData(5, 100)]
    public void Capacity_ByGrade(int grade, int capacity) => Assert.Equal(capacity, MaterialInventory.Capacity(grade));
}
