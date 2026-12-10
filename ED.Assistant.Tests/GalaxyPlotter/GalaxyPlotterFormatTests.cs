using System.Text;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;
using static ED.Assistant.Tests.GalaxyPlotter.GalaxySamples;

namespace ED.Assistant.Tests.GalaxyPlotter;

/// <summary>Reading a Galaxy Plotter route: its results link, and the reply of Spansh's results API.</summary>
public sealed class GalaxyPlotterFormatTests
{
    private static (bool Ok, IReadOnlyList<GalaxyJump> Jumps, string Error) Parse(string json)
    {
        var ok = GalaxyPlotterFormat.TryParseResults(Encoding.UTF8.GetBytes(json), out var jumps, out var error);
        return (ok, jumps, error);
    }

    [Theory]
    [InlineData(Link)]
    [InlineData("  https://spansh.co.uk/exact-plotter/results/" + Job + "?source=Sol&destination=Colonia  ")]
    [InlineData("spansh.co.uk/exact-plotter/results/" + Job)]
    [InlineData("https://www.spansh.co.uk/Exact-Plotter/results/" + Job + "/")]
    [InlineData("https://spansh.co.uk/api/results/" + Job)]
    [InlineData(Job)]
    public void Link_GalaxyPlotterResults_GiveTheJob(string link)
    {
        Assert.True(GalaxyPlotterFormat.TryParseLink(link, out var job));
        Assert.Equal(Job, job);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://example.com/exact-plotter/results/" + Job)]
    [InlineData("https://spansh.co.uk.evil.com/exact-plotter/results/" + Job)]
    [InlineData("https://spansh.co.uk/riches/results/" + Job)]   // another plotter: no refuel stops
    [InlineData("https://spansh.co.uk/plotter/results/" + Job)]  // the neutron plotter
    [InlineData("https://spansh.co.uk/exact-plotter")]
    [InlineData("https://spansh.co.uk/exact-plotter/results/")]
    [InlineData("https://spansh.co.uk/exact-plotter/results/not a job")]
    [InlineData("https://spansh.co.uk/results/" + Job)]
    [InlineData("short")]
    public void Link_AnythingElse_IsRefused(string? link)
    {
        Assert.False(GalaxyPlotterFormat.TryParseLink(link, out var job));
        Assert.Equal(string.Empty, job);
    }

    [Fact]
    public void Results_OnlySystemRefuelAndNeutron_InRouteOrder()
    {
        var (ok, jumps, error) = Parse(Reply);

        Assert.True(ok, error);
        // The "jumps" inside "parameters" are not the route
        Assert.Equal(Systems, jumps.Select(j => j.System));
        Assert.Equal(new[] { false, false, true, false }, jumps.Select(j => j.Refuel));
        Assert.Equal(new[] { false, true, true, false }, jumps.Select(j => j.Neutron));
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void Results_TheResultItself_NumbersAsFlags_NamelessSkipped()
    {
        var (ok, jumps, _) = Parse("""
            {"jumps":[
              {"system":" Sol ","must_refuel":1,"has_neutron":0},
              {"name":"","must_refuel":true},
              {"must_refuel":true},
              "junk",
              {"name":"Sirius","must_refuel":null,"has_neutron":{"nested":true},"extra":[1,2,{"a":3}]}],}
            """);

        Assert.True(ok);
        Assert.Equal(new[] { new GalaxyJump("Sol", true, false), new GalaxyJump("Sirius", false, false) }, jumps);
    }

    [Fact]
    public void Results_ErrorsAreExplained()
    {
        Assert.Equal((false, "The Spansh route has no systems."), Error(Parse("""{"result":{"jumps":[]}}""")));
        Assert.Equal((false, "Spansh couldn't plot this route: Could not find a route"),
            Error(Parse("""{"error":"Could not find a route","status":"failed"}""")));
        // Neutron plotter results have "system_jumps", Road to Riches a list: neither is a Galaxy Plotter route
        Assert.StartsWith("Spansh's reply has no Galaxy Plotter route", Parse("""{"result":{"system_jumps":[{"system":"Sol"}]}}""").Error);
        Assert.StartsWith("Spansh's reply has no Galaxy Plotter route", Parse("""{"result":[{"name":"Sol","bodies":[]}]}""").Error);
        Assert.Equal((false, "Spansh's reply isn't a Galaxy Plotter route."), Error(Parse("[1,2]")));
        Assert.Equal((false, "Spansh's reply isn't a Galaxy Plotter route."), Error(Parse("{ broken")));
        Assert.Equal((false, "Spansh's reply isn't a Galaxy Plotter route."), Error(Parse("")));

        static (bool, string) Error((bool Ok, IReadOnlyList<GalaxyJump> Jumps, string Error) parsed)
        {
            Assert.Empty(parsed.Jumps);
            return (parsed.Ok, parsed.Error);
        }
    }

    [Fact]
    public void Results_ALongRoute_IsReadWhole()
    {
        var json = new StringBuilder("""{"result":{"jumps":[""");
        for (var i = 0; i < 5000; i++)
            json.Append(i == 0 ? "" : ",").Append($$"""{"name":"System {{i}}","must_refuel":{{(i % 50 == 0 ? "true" : "false")}},"has_neutron":true,"x":1.5,"y":2,"z":3}""");
        json.Append("]}}");

        var (ok, jumps, _) = Parse(json.ToString());

        Assert.True(ok);
        Assert.Equal(5000, jumps.Count);
        Assert.Equal(100, jumps.Count(j => j.Refuel));
        Assert.Equal("System 4999", jumps[^1].System);
    }

    [Fact]
    public void Route_CountsAndNext_AreKeptPerRoute()
    {
        var jumps = Parse(Reply).Jumps;
        var route = new GalaxyRoute("Route", "link", DateTime.UtcNow, jumps, ["colonia", "Achenar", "Colonia", Systems[0]]);

        // Unknown and repeated names are dropped; the first visited stays first
        Assert.Equal(new[] { "colonia", Systems[0] }, route.Visited);
        Assert.Equal((2, 1, 2, 1), (route.VisitedCount, route.RefuelCount, route.NeutronCount, route.NextIndex));
        Assert.Equal(Systems[1], route.Next?.System);
        Assert.False(route.IsComplete);
        Assert.True(route.HasSystem("COLONIA"));
        Assert.False(route.HasSystem("Sol"));

        // Nothing to change: the same object
        Assert.Same(route, route.WithVisited("Colonia"));
        Assert.Same(route, route.WithVisited("Sol"));
        Assert.Same(route, route.WithVisited(Systems[1], false));

        var next = route.WithVisited(Systems[1].ToUpperInvariant());
        Assert.Equal(Systems[1], next.Visited[^1]);
        Assert.Same(route.Jumps, next.Jumps);
        Assert.Equal(2, next.NextIndex);

        var done = next.WithVisited(Systems[2]);
        Assert.True(done.IsComplete);
        Assert.Null(done.Next);
        Assert.Equal(-1, done.NextIndex);

        var back = done.WithVisited("colonia", false);
        Assert.Equal(new[] { Systems[0], Systems[1], Systems[2] }, back.Visited);
        Assert.Equal(3, back.NextIndex);
    }
}
