using System.Globalization;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Tests.State;

/// <summary>Planets worth mapping, player interdictions and high-gravity approaches, through the state applier.</summary>
public sealed class SafetyAndValueStateTests
{
    private const long System = 5068732340657;

    private static string Scan(int bodyId, string planetClass, double massEm = 1.0, string terraform = "", bool discovered = false,
        bool mapped = false, double gravity = 9.8, string scanType = "Detailed") =>
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","ScanType":"{{scanType}}","BodyName":"Byeia Aod ZB-F c11-8 {{bodyId}}","BodyID":{{bodyId}},"StarSystem":"Byeia Aod ZB-F c11-8","SystemAddress":{{System}},"DistanceFromArrivalLS":512.3,"TidalLock":false,"TerraformState":"{{terraform}}","PlanetClass":"{{planetClass}}","Atmosphere":"","Volcanism":"","MassEM":{{massEm.ToString(CultureInfo.InvariantCulture)}},"Radius":6371000.0,"SurfaceGravity":{{gravity.ToString(CultureInfo.InvariantCulture)}},"SurfaceTemperature":288.0,"SurfacePressure":101325.0,"Landable":false,"WasDiscovered":{{(discovered ? "true" : "false")}},"WasMapped":{{(mapped ? "true" : "false")}},"WasFootfalled":false}""";

    private static readonly string Star =
        $$"""{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","ScanType":"AutoScan","BodyName":"Byeia Aod ZB-F c11-8 A","BodyID":0,"StarSystem":"Byeia Aod ZB-F c11-8","SystemAddress":{{System}},"DistanceFromArrivalLS":0.0,"StarType":"N","StellarMass":1.4,"WasDiscovered":true,"WasMapped":false,"WasFootfalled":false}""";

    private static string Approach(int bodyId) =>
        $$"""{"timestamp":"2026-01-01T10:05:00Z","event":"ApproachBody","StarSystem":"Byeia Aod ZB-F c11-8","SystemAddress":{{System}},"Body":"Byeia Aod ZB-F c11-8 {{bodyId}}","BodyID":{{bodyId}}}""";

    private static string Interdicted(bool isPlayer, bool submitted = false) =>
        $$"""{"timestamp":"2026-01-01T10:06:00Z","event":"Interdicted","Submitted":{{(submitted ? "true" : "false")}},"Interdictor":"{{(isPlayer ? "Jameson" : "$npc_name_decorate:#name=Kara Moss;")}}","Interdictor_Localised":{{(isPlayer ? "null" : "\"Kara Moss\"")}},"IsPlayer":{{(isPlayer ? "true" : "false")}},"Faction":"Pirates"}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task EarthLikeWorld_IsAnnounced_WithItsMappedValue()
    {
        var state = await ApplyAsync(Scan(3, "Earthlike body"));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<BodyValueAlert>());
        Assert.Equal(3, alert.BodyId);
        Assert.Equal("Earth-like world", alert.Kind);
        Assert.Equal(4_433_370, alert.MappedValue);
        Assert.True(alert.FirstDiscovery);
        Assert.False(alert.AlreadyMapped);
    }

    [Fact]
    public async Task TerraformableAndDiscovered_IsAnnouncedAsNotFirst()
    {
        var state = await ApplyAsync(Scan(4, "High metal content body", 0.5, "Terraformable", discovered: true, mapped: true));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<BodyValueAlert>());
        Assert.Equal("Terraformable high metal content world", alert.Kind);
        Assert.False(alert.FirstDiscovery);
        Assert.True(alert.AlreadyMapped);
    }

    [Theory]
    [InlineData("Rocky body")]
    [InlineData("High metal content body")]
    [InlineData("Sudarsky class II gas giant")]
    public async Task OrdinaryPlanets_AreNotAnnounced(string planetClass)
    {
        var state = await ApplyAsync(Scan(5, planetClass));

        Assert.Empty(state.PendingAnnouncements.OfType<BodyValueAlert>());
    }

    [Fact]
    public async Task SameBodyScannedAgain_IsAnnouncedOnce()
    {
        var state = await ApplyAsync(Scan(3, "Water world"), Scan(3, "Water world"));

        Assert.Single(state.PendingAnnouncements.OfType<BodyValueAlert>());
    }

    [Fact]
    public async Task NavBeaconDataAndStars_AreNotAnnounced()
    {
        var state = await ApplyAsync(Scan(3, "Earthlike body", scanType: "NavBeaconDetail"), Star);

        Assert.Empty(state.PendingAnnouncements.OfType<BodyValueAlert>());
    }

    [Fact]
    public async Task PlayerInterdiction_IsAnnouncedWithTheName()
    {
        var state = await ApplyAsync(Interdicted(isPlayer: true, submitted: true));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<PlayerInterdictionAlert>());
        Assert.Equal("Jameson", alert.Interdictor);
        Assert.True(alert.Submitted);
    }

    [Fact]
    public async Task NpcInterdiction_IsNotAnnounced()
    {
        var state = await ApplyAsync(Interdicted(isPlayer: false));

        Assert.Empty(state.PendingAnnouncements);
    }

    [Fact]
    public async Task ApproachingAHighGravityBody_IsAnnounced()
    {
        var state = await ApplyAsync(Scan(6, "Rocky body", gravity: 23.5), Approach(6));

        var alert = Assert.Single(state.PendingAnnouncements.OfType<HighGravityAlert>());
        Assert.Equal("Byeia Aod ZB-F c11-8 6", alert.BodyName);
        Assert.Equal(2.4, alert.Gravity, 1);
    }

    [Theory]
    [InlineData(9.8)]
    [InlineData(14.0)]
    public async Task ApproachingALowGravityBody_IsNotAnnounced(double gravity)
    {
        var state = await ApplyAsync(Scan(6, "Rocky body", gravity: gravity), Approach(6));

        Assert.Empty(state.PendingAnnouncements.OfType<HighGravityAlert>());
    }

    [Fact]
    public async Task ApproachingAnUnscannedBody_IsNotAnnounced()
    {
        var state = await ApplyAsync(Approach(9));

        Assert.Empty(state.PendingAnnouncements);
    }

    [Fact]
    public async Task NewEvents_DontCrowdTheRecentEvents()
    {
        var state = await ApplyAsync(Approach(9), Interdicted(isPlayer: true));

        Assert.Empty(state.RecentEvents);
    }
}
