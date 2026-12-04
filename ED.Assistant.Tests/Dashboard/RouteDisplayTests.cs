using ED.Assistant.Application.Route;
using ED.Assistant.Domain.Route;
using ED.Assistant.Presentation.Helpers.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

/// <summary>The dashboard route card.</summary>
public sealed class RouteDisplayTests
{
    private static readonly NavRouteEntry Colonia = new("Colonia", 3238296097059, "K", -9530.5, -910.28, 19808.13);

    private static RouteProgress Progress(int? toScoopable, int? fuelJumps, int jumpsLeft = 23, params NavRouteEntry[] upcoming) =>
        new(Colonia, jumpsLeft, 1812.46, upcoming.Length == 0 ? [Colonia] : upcoming, toScoopable, fuelJumps);

    [Fact]
    public void NoRoute_IsHidden()
    {
        var display = RouteDisplay.From(null);

        Assert.Same(RouteDisplay.Hidden, display);
        Assert.False(display.IsVisible);
        Assert.Empty(display.Upcoming);
    }

    [Fact]
    public void Route_SaysWhereAndHowFar()
    {
        var display = RouteDisplay.From(Progress(2, 6));

        Assert.True(display.IsVisible);
        Assert.False(display.IsFuelLow);
        Assert.Equal("Route to Colonia", display.Title);
        Assert.Equal("23 jumps · 1,812.5 ly", display.Summary);
        Assert.Equal("Fuel for 6 jumps · scoopable star in 2 jumps", display.Fuel);
    }

    [Theory]
    [InlineData(1, 1, 1, "Fuel for 1 jump · scoopable star next jump", false)]
    [InlineData(null, 2, 5, "Fuel for 2 jumps · no scoopable star ahead", true)]
    [InlineData(4, 3, 9, "Fuel for 3 jumps · scoopable star in 4 jumps", true)]
    [InlineData(3, null, 9, "Fuel use known after the next jump · scoopable star in 3 jumps", false)]
    public void FuelLine(int? toScoopable, int? fuelJumps, int jumpsLeft, string expected, bool low)
    {
        var display = RouteDisplay.From(Progress(toScoopable, fuelJumps, jumpsLeft));

        Assert.Equal(expected, display.Fuel);
        Assert.Equal(low, display.IsFuelLow);
    }

    [Fact]
    public void Stops_SayWhatTheStarIsGoodFor()
    {
        var display = RouteDisplay.From(Progress(1, 6, 23,
            new NavRouteEntry("Scoop", 1, "K_OrangeGiant", 0, 0, 0),
            new NavRouteEntry("Neutron", 2, "N", 0, 0, 0),
            new NavRouteEntry("Dwarf", 3, "DA", 0, 0, 0),
            new NavRouteEntry("Brown", 4, "", 0, 0, 0)));

        Assert.Equal(new[] { "K_OrangeGiant · Scoop", "N · Neutron", "DA · White dwarf", "? · No scoop" },
            display.Upcoming.Select(s => s.Label));
        Assert.Equal(new[] { true, false, false, false }, display.Upcoming.Select(s => s.IsScoopable));
        Assert.Equal(new[] { false, true, true, false }, display.Upcoming.Select(s => s.IsHazard));
        Assert.Equal("Scoop", display.Upcoming[0].Name);
    }
}
