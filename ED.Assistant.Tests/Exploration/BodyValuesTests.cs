using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Exploration;

namespace ED.Assistant.Tests.Exploration;

/// <summary>The exploration payout formula, checked against values computed independently from it.</summary>
public sealed class BodyValuesTests
{
    [Theory]
    // Earth-like world of 1 Earth mass: the classic ~4.4 million for a first discovery mapped
    [InlineData("Earthlike body", "", 1.0, true, true, true, 4_433_370)]
    [InlineData("Earthlike body", "", 1.0, false, true, true, 3_731_232)]
    [InlineData("Earthlike body", "", 1.0, false, true, false, 1_536_321)]
    [InlineData("Earthlike body", "", 1.0, true, false, true, 737_434)]
    [InlineData("High metal content body", "Terraformable", 0.5, true, true, true, 2_574_203)]
    [InlineData("Water world", "", 0.8, true, true, true, 1_561_819)]
    [InlineData("High metal content body", "", 2.0, true, true, true, 248_997)]
    [InlineData("Sudarsky class II gas giant", "", 300.0, true, true, true, 418_121)]
    [InlineData("Rocky body", "", 0.01, true, true, true, 6_224)]
    // Never below 500 credits
    [InlineData("Icy body", "", 0.001, false, false, false, 500)]
    public void Planet(string planetClass, string terraform, double mass, bool firstDiscoverer, bool mapped, bool firstMapped,
        long expected)
    {
        var value = BodyValues.Planet(planetClass, BodyValues.IsTerraformable(terraform), mass, firstDiscoverer, mapped, firstMapped);

        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("Terraformable", true)]
    [InlineData("Terraforming", true)]
    [InlineData("Terraformed", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTerraformable(string? state, bool terraformable) => Assert.Equal(terraformable, BodyValues.IsTerraformable(state));

    [Theory]
    [InlineData("Earthlike body", false, true)]
    [InlineData("Water world", false, true)]
    [InlineData("Ammonia world", false, true)]
    [InlineData("Rocky body", true, true)]
    [InlineData("High metal content body", false, false)]
    [InlineData("Sudarsky class II gas giant", false, false)]
    public void IsNotableKind(string planetClass, bool terraformable, bool notable) =>
        Assert.Equal(notable, BodyValues.IsNotableKind(planetClass, terraformable));

    [Theory]
    [InlineData("Earthlike body", true, "Earth-like world")]
    [InlineData("Water world", false, "Water world")]
    [InlineData("Water world", true, "Terraformable water world")]
    [InlineData("High metal content body", true, "Terraformable high metal content world")]
    [InlineData("Sudarsky class II gas giant", false, "Class II gas giant")]
    [InlineData("Some new body", false, "Some new body")]
    [InlineData("", false, "Planet")]
    public void KindName(string planetClass, bool terraformable, string name) =>
        Assert.Equal(name, BodyValues.KindName(planetClass, terraformable));

    [Theory]
    [InlineData("K", 1.0, false, 1_218)]
    [InlineData("M", 0.8, true, 3_158)]
    [InlineData("N", 1.4, true, 60_076)]
    [InlineData("DA", 0.6, false, 14_184)]
    public void Star(string starType, double mass, bool firstDiscoverer, long expected) =>
        Assert.Equal(expected, BodyValues.Star(starType, mass, firstDiscoverer));

    [Fact]
    public void Estimate_Planet_ScannedAndMapped()
    {
        var estimate = BodyValues.Estimate(new ScanEvent { PlanetClass = "Earthlike body", MassEM = 1.0 })!.Value;

        Assert.Equal(737_434, estimate.ScanValue);
        Assert.Equal(4_433_370, estimate.MappedValue);
        Assert.Equal(4_433_370, estimate.BestValue);
        Assert.True(estimate.IsNotable);
    }

    [Fact]
    public void Estimate_Star_CantBeMapped()
    {
        var estimate = BodyValues.Estimate(new ScanEvent { StarType = "K", StellarMass = 1.0, WasDiscovered = true })!.Value;

        Assert.Equal(1_218, estimate.ScanValue);
        Assert.Null(estimate.MappedValue);
        Assert.Equal(1_218, estimate.BestValue);
        Assert.False(estimate.IsNotable);
    }

    [Fact]
    public void Estimate_NothingForBeltsAndUnscannedBodies()
    {
        Assert.Null(BodyValues.Estimate(new ScanEvent()));
        Assert.Null(BodyValues.Estimate(null));
    }
}
