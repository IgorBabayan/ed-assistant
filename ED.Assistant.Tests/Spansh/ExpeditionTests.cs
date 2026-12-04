using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Tests.Spansh;

/// <summary>Progress along an imported route.</summary>
public sealed class ExpeditionTests
{
    private static Expedition Route(params string[] visited) => new("Test", ExpeditionKind.RoadToRiches, "test.csv", DateTime.UtcNow,
    [
        new ExpeditionStop("Sol", 0, [new ExpeditionBody("Sol 3", "Earth-like world", 1_000)]),
        new ExpeditionStop("Alpha Centauri", 1, [new ExpeditionBody("Alpha Centauri 1", "Water world", 500)]),
        new ExpeditionStop("Sirius", 2, [])
    ], visited);

    [Fact]
    public void NewRoute_StartsAtTheFirstStop()
    {
        var route = Route();

        Assert.Equal((0, 0, false), (route.VisitedCount, route.NextIndex, route.IsComplete));
        Assert.Equal("Sol", route.Next?.System);
        Assert.Equal(1_500, route.Value);
    }

    [Fact]
    public void Visiting_IsCaseInsensitive_AndMovesTheNextStop()
    {
        var route = Route().WithVisited("sol");

        Assert.True(route.IsVisited("SOL"));
        Assert.Equal(new[] { "Sol" }, route.Visited);
        Assert.Equal("Alpha Centauri", route.Next?.System);
        Assert.Equal(1_000, route.VisitedValue);
    }

    [Fact]
    public void SkippedStops_StayNext()
    {
        var route = Route("Alpha Centauri", "Sirius");

        Assert.Equal(0, route.NextIndex);
        Assert.Equal(2, route.VisitedCount);
    }

    [Fact]
    public void AllVisited_IsComplete()
    {
        var route = Route("Sol", "Alpha Centauri", "Sirius");

        Assert.True(route.IsComplete);
        Assert.Equal(-1, route.NextIndex);
        Assert.Null(route.Next);
    }

    [Fact]
    public void Ticking_NothingNew_IsTheSameRoute_AndCanBeUndone()
    {
        var route = Route("Sol");

        Assert.Same(route, route.WithVisited("Sol"));
        Assert.Same(route, route.WithVisited("Achenar"));
        Assert.Empty(route.WithVisited("Sol", false).Visited);
    }

    [Fact]
    public void SavedVisits_OfOtherSystemsOrTwice_AreDropped()
        => Assert.Equal(new[] { "Sol" }, Route("Sol", "sol", "Achenar").Visited);

    [Theory]
    [InlineData(ExpeditionKind.RoadToRiches, "Road to Riches")]
    [InlineData(ExpeditionKind.Exobiology, "Expressway to Exomastery")]
    [InlineData(ExpeditionKind.Route, "Route")]
    public void KindName(ExpeditionKind kind, string name) => Assert.Equal(name, Expedition.KindName(kind));
}
