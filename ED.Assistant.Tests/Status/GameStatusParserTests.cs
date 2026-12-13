using System.Text;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Tests.Status;

/// <summary>Status.json is read from its bytes; only the fields the assistant uses are kept.</summary>
public sealed class GameStatusParserTests
{
    private const string OnFoot =
        """
        { "timestamp":"2026-12-03T21:15:02Z", "event":"Status", "Flags":2097152, "Flags2":17,
          "Oxygen":1.0, "Health":1.0, "Temperature":293.4, "SelectedWeapon":"$humanoid_fists_name;",
          "Gravity":0.08, "LegalState":"Clean",
          "Latitude":-12.345678, "Longitude":123.456789, "Heading":45, "Altitude":0,
          "BodyName":"Byeia Aod ZB-F c11-8 2 a", "PlanetRadius":1834567.5,
          "Destination":{ "System":1, "Body":5, "Name":"Somewhere else" } }
        """;

    private static bool Parse(string json, out GameStatus status) =>
        GameStatusParser.TryParse(Encoding.UTF8.GetBytes(json), out status);

    [Fact]
    public void OnFoot_ReadsPositionBodyAndFlags()
    {
        Assert.True(Parse(OnFoot, out var status));

        Assert.Equal(new DateTimeOffset(2026, 12, 3, 21, 15, 2, TimeSpan.Zero), status.Timestamp);
        Assert.Equal(GameStatus.HasLatLongFlag, status.Flags);
        Assert.True(status.IsOnFoot);
        Assert.True(status.HasPosition);
        Assert.Equal(-12.345678, status.Latitude);
        Assert.Equal(123.456789, status.Longitude);
        Assert.Equal(1834567.5, status.PlanetRadius);
        // Destination.Name is nested and must not be taken for the body
        Assert.Equal("Byeia Aod ZB-F c11-8 2 a", status.BodyName);
    }

    [Fact]
    public void InSpace_HasNoPosition()
    {
        Assert.True(Parse("""
            { "timestamp":"2026-12-03T21:15:02Z", "event":"Status", "Flags":16777240,
              "Pips":[4,8,0], "FireGroup":0, "GuiFocus":0,
              "Fuel":{ "FuelMain":32.0, "FuelReservoir":0.63 }, "Cargo":0.0 }
            """, out var status));

        Assert.False(status.HasPosition);
        Assert.False(status.IsOnFoot);
        Assert.Null(status.BodyName);
        Assert.Equal(16777240u, status.Flags);
        // Fuel is nested; only the main tank is kept
        Assert.Equal(32.0, status.FuelMain);
    }

    [Fact]
    public void SurfaceScanner_ReadsTheFocusAndTheTarget()
    {
        Assert.True(Parse("""
            { "timestamp":"2026-12-13T09:00:00Z", "event":"Status", "Flags":16777224, "GuiFocus":10,
              "Destination":{ "System":42, "Body":7, "Name":"Schee Flyuae GC-I c24-443 C 3" } }
            """, out var status));

        Assert.Equal(GameStatus.SurfaceScannerFocus, status.GuiFocus);
        Assert.True(status.IsMappingSurface);
        Assert.Null(status.BodyName);
        Assert.Equal("Schee Flyuae GC-I c24-443 C 3", status.DestinationName);
        // Not near the body: the target is the one being mapped
        Assert.Equal("Schee Flyuae GC-I c24-443 C 3", status.MappingBody);
    }

    [Fact]
    public void MappingBody_IsTheNearbyBody_AndNoneOutsideTheSurfaceScanner()
    {
        Assert.Equal("Near", new GameStatus(default, 0, 0, null, null, null, "Near", GuiFocus: 10, DestinationName: "Target").MappingBody);
        Assert.Null(new GameStatus(default, 0, 0, null, null, null, "Near", GuiFocus: 9, DestinationName: "Target").MappingBody);

        // On foot the destination object is read too, and never taken for the body
        Assert.True(Parse(OnFoot, out var status));
        Assert.Equal("Somewhere else", status.DestinationName);
        Assert.Equal(0, status.GuiFocus);
    }

    [Theory]
    [InlineData("""{ "GuiFocus":"ten", "Destination":5, "Flags":1 }""")]
    [InlineData("""{ "GuiFocus":{ "a":1 }, "Destination":{ "Name":7, "More":{ "x":[1] } }, "Flags":1 }""")]
    public void OddFocusOrDestination_IsUnknown_AndTheRestStillRead(string json)
    {
        Assert.True(Parse(json, out var status));
        Assert.Equal(0, status.GuiFocus);
        Assert.Null(status.DestinationName);
        Assert.Equal(1u, status.Flags);
    }

    [Fact]
    public void OnFoot_HasNoFuel()
    {
        Assert.True(Parse(OnFoot, out var status));
        Assert.Null(status.FuelMain);
    }

    [Theory]
    [InlineData("""{ "Fuel":12.5, "Flags":1 }""")]
    [InlineData("""{ "Fuel":{ "FuelReservoir":0.5 }, "Flags":1 }""")]
    [InlineData("""{ "Fuel":{ "FuelMain":"full", "Extra":{ "a":[1,2] } }, "Flags":1 }""")]
    public void OddFuel_IsUnknown_AndTheRestStillRead(string json)
    {
        Assert.True(Parse(json, out var status));
        Assert.Null(status.FuelMain);
        Assert.Equal(1u, status.Flags);
    }

    [Fact]
    public void Utf8Bom_IsIgnored()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(OnFoot)).ToArray();

        Assert.True(GameStatusParser.TryParse(bytes, out var status));
        Assert.True(status.HasPosition);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("{ \"timestamp\":\"2026-12-03T21:15:02Z\", \"Flags\":2097152, \"Latit")]
    public void EmptyOrHalfWritten_IsRejected(string json) => Assert.False(Parse(json, out _));

    [Fact]
    public void UnexpectedShapes_AreSkipped()
    {
        Assert.True(Parse("""
            { "Flags":{ "nested":1 }, "Latitude":[1,2], "Longitude":10.5, "PlanetRadius":"big", "BodyName":"" }
            """, out var status));

        Assert.Equal(0u, status.Flags);
        Assert.Null(status.Latitude);
        Assert.Equal(10.5, status.Longitude);
        Assert.Null(status.PlanetRadius);
        Assert.Null(status.BodyName);
        Assert.False(status.HasPosition);
    }
}
