using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.System;

namespace ED.Assistant.Tests.Domain;

public class SystemStructureBuilderTests
{
    private const long SystemAddress = 100;

    private static readonly SystemStructureBuilder Builder = new();

    private static ScanEvent Scan(int bodyId, string name, string starType = "", string planetClass = "",
        long systemAddress = SystemAddress, params (string Type, int BodyId)[] parents) => new()
    {
        BodyId = bodyId,
        BodyName = name,
        StarType = starType,
        PlanetClass = planetClass,
        SystemAddress = systemAddress,
        Parents = parents.Length == 0
            ? null
            : parents.Select(p => new Parent { Type = p.Type, BodyId = p.BodyId }).ToList()
    };

    private static JournalState StateWith(params ScanEvent[] scans)
    {
        var state = new JournalState { Location = new LocationEvent { SystemAddress = SystemAddress } };
        foreach (var scan in scans)
            state.Scans[scan.BodyId] = scan;
        return state;
    }

    private static int CountNodes(IEnumerable<SystemBodyNode> nodes)
        => nodes.Sum(n => 1 + CountNodes(n.Children));

    [Fact]
    public void Build_ThrowsOnNullState()
        => Assert.Throws<ArgumentNullException>(() => Builder.Build(null!));

    [Fact]
    public void Build_WithoutCurrentSystem_IsEmpty()
    {
        var state = new JournalState();
        state.Scans[0] = Scan(0, "Sol", starType: "G");

        Assert.Empty(Builder.Build(state).Roots);
    }

    [Fact]
    public void Build_NestsBodiesUnderTheirParents()
    {
        var state = StateWith(
            Scan(0, "Sol", starType: "G"),
            Scan(3, "Sol 3", planetClass: "Earthlike body", parents: [("Star", 0)]),
            Scan(4, "Sol 3 a", planetClass: "Rocky body", parents: [("Planet", 3), ("Star", 0)]));

        var root = Assert.Single(Builder.Build(state).Roots);

        Assert.Equal("Sol", root.Name);
        Assert.Equal("Star", root.Type);
        Assert.Null(root.Parent);

        var planet = Assert.Single(root.Children);
        Assert.Equal("Planet", planet.Type);
        Assert.Same(root, planet.Parent);
        Assert.Same(state.Scans[3], planet.Scan);

        var moon = Assert.Single(planet.Children);
        Assert.Equal("Sol 3 a", moon.Name);
        Assert.Same(planet, moon.Parent);
    }

    [Fact]
    public void Build_SkipsNullParents()
    {
        // "Null" entries are barycentres: the first real parent wins
        var state = StateWith(
            Scan(0, "A", starType: "K"),
            Scan(5, "A 1", planetClass: "Icy body", parents: [("Null", 1), ("Star", 0)]));

        var root = Assert.Single(Builder.Build(state).Roots);
        Assert.Equal(5, Assert.Single(root.Children).BodyId);
    }

    [Fact]
    public void Build_BodiesWithUnknownParent_BecomeRoots()
    {
        var state = StateWith(
            Scan(0, "A", starType: "K"),
            Scan(7, "A 7", planetClass: "Icy body", parents: [("Star", 42)]),
            Scan(8, "A 8", planetClass: "Icy body"));

        var roots = Builder.Build(state).Roots;

        Assert.Equal(3, roots.Count);
        Assert.All(roots, r => Assert.Empty(r.Children));
    }

    [Fact]
    public void Build_IgnoresBodiesFromOtherSystems()
    {
        var state = StateWith(
            Scan(0, "A", starType: "K"),
            Scan(1, "Elsewhere", starType: "M", systemAddress: 999));

        var root = Assert.Single(Builder.Build(state).Roots);
        Assert.Equal("A", root.Name);
    }

    [Fact]
    public void Build_AttachesSignalsOnlyFromTheSameSystem()
    {
        var state = StateWith(
            Scan(1, "A 1", planetClass: "Rocky body"),
            Scan(2, "A 2", planetClass: "Rocky body"));
        state.FSSSignals[1] = new FSSBodySignalsEvent { BodyId = 1, SystemAddress = SystemAddress };
        state.FSSSignals[2] = new FSSBodySignalsEvent { BodyId = 2, SystemAddress = 999 };

        var roots = Builder.Build(state).Roots.ToDictionary(r => r.BodyId);

        Assert.Same(state.FSSSignals[1], roots[1].Signals);
        Assert.Null(roots[2].Signals);
    }

    [Theory]
    [InlineData("G", "", "Sol", "Star")]
    [InlineData("", "Water world", "Sol 2", "Planet")]
    [InlineData("", "", "Sol A Belt Cluster 1", "Belt Cluster")]
    [InlineData("", "", "Sol A Ring", "Unknown")]
    public void Build_ClassifiesBodies(string starType, string planetClass, string name, string expected)
    {
        var state = StateWith(Scan(1, name, starType, planetClass));

        Assert.Equal(expected, Assert.Single(Builder.Build(state).Roots).Type);
    }

    [Fact]
    public void Build_DoesNotLoopOnCyclicParents()
    {
        var state = StateWith(
            Scan(1, "A", planetClass: "Icy body", parents: [("Planet", 2)]),
            Scan(2, "B", planetClass: "Icy body", parents: [("Planet", 1)]));

        var roots = Builder.Build(state).Roots;

        Assert.Single(roots);
        Assert.Equal(2, CountNodes(roots));
    }
}
