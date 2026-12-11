using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.System;
using ED.Assistant.Presentation.ViewModels.System;
using ED.Assistant.Tests.Inventory;
using Material.Icons;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The body tree of the System page: search, signals filter, distance sort, selection.</summary>
public sealed class SystemViewModelTests
{
    // Star (0 ls)
    // ├─ Planet 2 (900 ls)
    // │  └─ Planet 2 a (905 ls, 3 biological signals)
    // └─ Planet 1 (120 ls)
    private static IReadOnlyList<SystemBodyNode> Structure()
    {
        var star = Node(0, "Byeia Aod", "Star", 0, starType: "M");
        var planet2 = Node(2, "Byeia Aod 2", "Planet", 900);
        var moon = Node(3, "Byeia Aod 2 a", "Planet", 905);
        moon.Signals = new FSSBodySignalsEvent
        {
            BodyId = 3,
            Signals = [new SignalItem { TypeId = "$SAA_SignalType_Biological;", Name = "Biological", Count = 3 }]
        };
        var planet1 = Node(1, "Byeia Aod 1", "Planet", 120);

        planet2.Children.Add(moon);
        star.Children.Add(planet2);
        star.Children.Add(planet1);
        return [star];
    }

    private static SystemBodyNode Node(int id, string name, string type, double distance, string starType = "") => new()
    {
        BodyId = id,
        Name = name,
        Type = type,
        Scan = new ScanEvent
        {
            BodyId = id,
            BodyName = name,
            DistanceFromArrivalLS = distance,
            StarType = starType,
            PlanetClass = type == "Planet" ? "Icy body" : string.Empty
        }
    };

    private static IEnumerable<string> Flatten(IEnumerable<SystemBodyNodeViewModel> bodies) =>
        bodies.SelectMany(b => new[] { b.Name }.Concat(Flatten(b.Children)));

    private static SystemViewModel CreateViewModel(MemoryExpansionStore? expansion = null) =>
        new(new NoopLoader(), PageServices.StateStore(), new SystemStructureBuilder(), PageServices.Cache(),
            expansion ?? new MemoryExpansionStore());

    [Fact]
    public void BuildTree_KeepsTheJournalOrder_AndStartsExpanded()
    {
        var tree = SystemBodyNodeViewModel.BuildTree(Structure());

        Assert.Equal(new[] { "Byeia Aod", "Byeia Aod 2", "Byeia Aod 2 a", "Byeia Aod 1" }, Flatten(tree));
        Assert.True(tree[0].IsExpanded);
        Assert.True(tree[0].Children[0].IsExpanded);
    }

    [Fact]
    public void BuildTree_SortsSiblingsByDistance()
    {
        var tree = SystemBodyNodeViewModel.BuildTree(Structure(), sortByDistance: true);

        Assert.Equal(new[] { "Byeia Aod", "Byeia Aod 1", "Byeia Aod 2", "Byeia Aod 2 a" }, Flatten(tree));
    }

    [Fact]
    public void BuildTree_SearchKeepsTheParentsOfAMatch()
    {
        var tree = SystemBodyNodeViewModel.BuildTree(Structure(), search: " 2 A ");

        Assert.Equal(new[] { "Byeia Aod", "Byeia Aod 2", "Byeia Aod 2 a" }, Flatten(tree));
    }

    [Fact]
    public void BuildTree_OnlyBodiesWithSignals()
    {
        var tree = SystemBodyNodeViewModel.BuildTree(Structure(), onlyWithSignals: true);

        Assert.Equal(new[] { "Byeia Aod", "Byeia Aod 2", "Byeia Aod 2 a" }, Flatten(tree));
        Assert.Equal(3, tree[0].Children[0].Children[0].SignalsTotalCount);
    }

    [Fact]
    public void BuildTree_NoMatch_IsEmpty()
        => Assert.Empty(SystemBodyNodeViewModel.BuildTree(Structure(), search: "Sol"));

    [Fact]
    public void Node_ShowsTheDesignValues()
    {
        var tree = SystemBodyNodeViewModel.BuildTree(Structure());
        var star = tree[0];
        var planet = star.Children[1];

        Assert.Equal(MaterialIconKind.WhiteBalanceSunny, star.TypeIcon);
        Assert.Equal(MaterialIconKind.Earth, planet.TypeIcon);
        Assert.Equal("120 ls", planet.DistanceLs);
        Assert.Equal("None", planet.Atmosphere);
        Assert.Equal("Not terraformable", planet.TerraformState);
        Assert.Equal("-", planet.ScanType);
    }

    [Fact]
    public void ApplyStructure_SelectsTheFirstBody()
    {
        using var vm = CreateViewModel();

        vm.ApplyStructure(Structure(), keepSelection: false);

        Assert.Equal("Byeia Aod", vm.SelectedBody?.Name);
        Assert.False(vm.HasNoBodies);
    }

    [Fact]
    public void Filters_KeepTheSelectedBody()
    {
        using var vm = CreateViewModel();
        vm.ApplyStructure(Structure(), keepSelection: false);
        vm.SelectedBody = SystemBodyNodeViewModel.Find(vm.Bodies, 3);

        vm.SortByDistance = true;

        Assert.Equal(3, vm.SelectedBody?.BodyId);

        vm.ApplyStructure(Structure(), keepSelection: true);

        Assert.Equal(3, vm.SelectedBody?.BodyId);
    }

    [Fact]
    public void Search_WithoutMatches_ShowsTheEmptyState()
    {
        using var vm = CreateViewModel();
        vm.ApplyStructure(Structure(), keepSelection: false);

        vm.SearchText = "Sol";

        Assert.Empty(vm.Bodies);
        Assert.Null(vm.SelectedBody);
        Assert.True(vm.HasNoBodies);

        vm.SearchText = string.Empty;

        Assert.Single(vm.Bodies);
    }

    [Fact]
    public void OnlyWithSignals_SelectsAVisibleBody()
    {
        using var vm = CreateViewModel();
        vm.ApplyStructure(Structure(), keepSelection: false);
        vm.SelectedBody = SystemBodyNodeViewModel.Find(vm.Bodies, 1);

        vm.OnlyWithSignals = true;

        // Planet 1 has no signals: the first visible body is selected instead
        Assert.Equal(0, vm.SelectedBody?.BodyId);
    }

    [Fact]
    public void ClosedBodies_SurviveRebuilds_TheNextVisitAndRun()
    {
        var expansion = new MemoryExpansionStore();
        using (var vm = CreateViewModel(expansion))
        {
            vm.ApplyStructure(Structure(), keepSelection: false, system: 7);
            SystemBodyNodeViewModel.Find(vm.Bodies, 2)!.IsExpanded = false;

            // Every scan rebuilds the tree, and so does a filter
            vm.ApplyStructure(Structure(), keepSelection: true, system: 7);
            vm.SortByDistance = true;
            Assert.False(SystemBodyNodeViewModel.Find(vm.Bodies, 2)!.IsExpanded);
            Assert.True(vm.Bodies[0].IsExpanded);
        }

        Assert.Equal(new[] { SystemViewModel.ExpansionKey(7, 2) }, expansion.Keys.Keys);

        using var again = CreateViewModel(expansion);
        again.ApplyStructure(Structure(), keepSelection: false, system: 7);
        Assert.False(SystemBodyNodeViewModel.Find(again.Bodies, 2)!.IsExpanded);

        SystemBodyNodeViewModel.Find(again.Bodies, 2)!.IsExpanded = true;
        Assert.Empty(expansion.Keys);
    }

    [Fact]
    public void NewSystem_OpensEveryBody_AndForgetsTheOldOne()
    {
        var expansion = new MemoryExpansionStore();
        using var vm = CreateViewModel(expansion);
        vm.ApplyStructure(Structure(), keepSelection: false, system: 7);
        vm.Bodies[0].IsExpanded = false;

        vm.ApplyStructure(Structure(), keepSelection: false, system: 8);

        Assert.True(vm.Bodies[0].IsExpanded);
        Assert.Empty(expansion.Keys);
    }
}
