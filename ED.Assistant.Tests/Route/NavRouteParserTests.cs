using System.Text;
using ED.Assistant.Domain.Route;

namespace ED.Assistant.Tests.Route;

/// <summary>NavRoute.json is read from its bytes; star classes decide where fuel can be scooped.</summary>
public sealed class NavRouteParserTests
{
    internal const string ThreeJumps =
        """
        { "timestamp":"2026-12-04T06:01:12Z", "event":"NavRoute", "Route":[
          { "StarSystem":"Sol", "SystemAddress":10477373803, "StarPos":[0.0,0.0,0.0], "StarClass":"G" },
          { "StarSystem":"Alpha Centauri", "SystemAddress":1458376315610, "StarPos":[3.03125,-0.09375,3.15625], "StarClass":"G" },
          { "StarSystem":"Barnard's Star", "SystemAddress":10477373804, "StarPos":[-3.03125,1.375,4.9375], "StarClass":"M" },
          { "StarSystem":"Sirius", "SystemAddress":121569805492, "StarPos":[6.25,-1.28125,-5.75], "StarClass":"A" } ] }
        """;

    private static bool Parse(string json, out IReadOnlyList<NavRouteEntry> route) =>
        NavRouteParser.TryParse(Encoding.UTF8.GetBytes(json), out route);

    [Fact]
    public void PlottedRoute_ReadsEverySystemInOrder()
    {
        Assert.True(Parse(ThreeJumps, out var route));

        Assert.Equal(new[] { "Sol", "Alpha Centauri", "Barnard's Star", "Sirius" }, route.Select(e => e.StarSystem));
        Assert.Equal(1458376315610, route[1].SystemAddress);
        Assert.Equal("M", route[2].StarClass);
        Assert.Equal((3.03125, -0.09375, 3.15625), (route[1].X, route[1].Y, route[1].Z));
        Assert.Equal(4.3771, route[0].DistanceTo(route[1]), 3);
    }

    [Theory]
    [InlineData("""{ "timestamp":"2026-12-04T06:01:12Z", "event":"NavRouteClear", "Route":[] }""")]
    [InlineData("""{ "timestamp":"2026-12-04T06:01:12Z", "event":"NavRouteClear" }""")]
    public void ClearedRoute_IsEmpty(string json)
    {
        Assert.True(Parse(json, out var route));
        Assert.Empty(route);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{ "event":"NavRoute", "Route":[ { "StarSystem":"Sol", "SystemAdd""")]
    public void EmptyOrHalfWritten_IsRejected(string json) => Assert.False(Parse(json, out _));

    [Fact]
    public void SystemsWithoutNameOrAddress_AndOddValues_AreSkipped()
    {
        Assert.True(Parse("""
            { "Route":[
              { "StarSystem":"", "SystemAddress":1, "StarClass":"K" },
              { "StarSystem":"No address", "StarClass":"K" },
              42,
              { "StarSystem":"Odd", "SystemAddress":7, "StarClass":5, "StarPos":{ "x":1 }, "Extra":[1,{}] },
              { "StarSystem":"Far", "SystemAddress":8, "StarPos":[1,2,3,4,"x"], "StarClass":"B" } ] }
            """, out var route));

        Assert.Equal(new[] { "Odd", "Far" }, route.Select(e => e.StarSystem));
        Assert.Equal("", route[0].StarClass);
        Assert.Equal((0d, 0d, 0d), (route[0].X, route[0].Y, route[0].Z));
        Assert.Equal((1d, 2d, 3d), (route[1].X, route[1].Y, route[1].Z));
    }

    [Theory]
    [InlineData("O", true)]
    [InlineData("B", true)]
    [InlineData("A", true)]
    [InlineData("F", true)]
    [InlineData("G", true)]
    [InlineData("K", true)]
    [InlineData("M", true)]
    [InlineData("K_OrangeGiant", true)]
    [InlineData("M_RedSuperGiant", true)]
    [InlineData("A_BlueWhiteSuperGiant", true)]
    [InlineData("AeBe", false)]
    [InlineData("TTS", false)]
    [InlineData("L", false)]
    [InlineData("T", false)]
    [InlineData("Y", false)]
    [InlineData("N", false)]
    [InlineData("DA", false)]
    [InlineData("H", false)]
    [InlineData("C", false)]
    [InlineData("W", false)]
    [InlineData("", false)]
    public void Scoopable_IsKgbfoam(string starClass, bool scoopable)
        => Assert.Equal(scoopable, NavRouteEntry.IsScoopableClass(starClass));

    [Fact]
    public void Hazards_AreNeutronStarsAndWhiteDwarfs()
    {
        Assert.True(new NavRouteEntry("PSR", 1, "N", 0, 0, 0).IsNeutron);
        Assert.True(new NavRouteEntry("WD", 2, "DAB", 0, 0, 0).IsWhiteDwarf);
        Assert.False(new NavRouteEntry("Sol", 3, "G", 0, 0, 0).IsNeutron);
        Assert.False(new NavRouteEntry("Sol", 3, "G", 0, 0, 0).IsWhiteDwarf);
    }
}
