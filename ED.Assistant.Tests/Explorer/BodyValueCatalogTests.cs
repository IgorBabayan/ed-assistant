using ED.Assistant.Domain.Exploration;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Valuation;

namespace ED.Assistant.Tests.Explorer;

public class BodyValueCatalogTests
{
    private static ExplorerBody Body(string planetClass, bool terraformable = false, bool wasDiscovered = true,
        bool wasMapped = true, bool isMapped = false, bool efficient = true, double? mass = null) => new()
    {
        PlanetClass = planetClass,
        IsTerraformable = terraformable,
        MassEm = mass,
        WasDiscovered = wasDiscovered,
        WasMapped = wasMapped,
        IsMapped = isMapped,
        IsEfficientMapping = efficient
    };

    [Fact]
    public void TryGet_FindsExactRow_CaseInsensitively()
    {
        Assert.True(BodyValueCatalog.TryGet("earthlike BODY", false, out var value));
        Assert.Equal("Earth-like World", value.DisplayName);
        Assert.Equal(270_290, value.Fss);
    }

    [Fact]
    public void TryGet_PrefersTerraformableRow()
    {
        Assert.True(BodyValueCatalog.TryGet("Water world", true, out var value));
        Assert.True(value.IsTerraformable);
        Assert.Equal(268_616, value.Fss);
    }

    [Fact]
    public void TryGet_TerraformableWithoutRow_FallsBackToRegularRow()
    {
        Assert.True(BodyValueCatalog.TryGet("Icy body", true, out var value));
        Assert.False(value.IsTerraformable);
        Assert.Equal("Icy Body", value.DisplayName);
    }

    [Fact]
    public void TryGet_UnknownClass_ReturnsFalse()
        => Assert.False(BodyValueCatalog.TryGet("Neutron star", false, out _));

    [Theory]
    [InlineData(true, true, false, ScanKind.Fss)]
    [InlineData(false, true, false, ScanKind.FssFirstDiscovery)]
    [InlineData(true, true, true, ScanKind.FssDss)]
    [InlineData(false, true, true, ScanKind.FssDss)]   // first discovered but already mapped
    [InlineData(true, false, true, ScanKind.FssDss)]   // first mapped only: listed as FSS+DSS
    [InlineData(false, false, true, ScanKind.FssFirstDiscoveryDss)]
    public void GetScanKind_FollowsDiscoveryAndMappingFlags(bool wasDiscovered, bool wasMapped, bool isMapped,
        ScanKind expected)
        => Assert.Equal(expected, BodyValueCatalog.GetScanKind(
            Body("Rocky body", wasDiscovered: wasDiscovered, wasMapped: wasMapped, isMapped: isMapped)));

    public static TheoryData<string, bool> Rows()
    {
        var rows = new TheoryData<string, bool>();
        foreach (var (planetClass, terraformable) in new[]
                 {
                     ("Ammonia world", false), ("Earthlike body", false), ("Water world", false), ("Water world", true),
                     ("High metal content body", false), ("High metal content body", true), ("Icy body", false),
                     ("Metal rich body", false), ("Rocky body", false), ("Rocky body", true), ("Rocky ice body", false),
                     ("Sudarsky class I gas giant", false), ("Sudarsky class II gas giant", false),
                     ("Sudarsky class III gas giant", false), ("Sudarsky class IV gas giant", false),
                     ("Sudarsky class V gas giant", false), ("Gas giant with ammonia based life", false),
                     ("Gas giant with water based life", false), ("Helium rich gas giant", false), ("Water giant", false)
                 })
            rows.Add(planetClass, terraformable);
        return rows;
    }

    // The wiki's unmapped columns have no Odyssey change: the formula at the median mass reproduces them
    [Theory]
    [MemberData(nameof(Rows))]
    public void Calculate_Unmapped_AtMedianMass_MatchesTheWikiTable(string planetClass, bool terraformable)
    {
        Assert.True(BodyValueCatalog.TryGet(planetClass, terraformable, out var row));
        Assert.Equal(terraformable, row.IsTerraformable);

        Assert.Equal(row.Fss, BodyValueCatalog.Calculate(Body(planetClass, terraformable, mass: row.MedianMass)));
        Assert.Equal(row.FssFirstDiscovery,
            BodyValueCatalog.Calculate(Body(planetClass, terraformable, wasDiscovered: false, mass: row.MedianMass)));
    }

    // The wiki's mapped columns predate Odyssey's mapping bonus: mapped values are about 30% higher
    [Theory]
    [MemberData(nameof(Rows))]
    public void Calculate_Mapped_AddsTheOdysseyBonusToTheWikiTable(string planetClass, bool terraformable)
    {
        Assert.True(BodyValueCatalog.TryGet(planetClass, terraformable, out var row));

        var mapped = BodyValueCatalog.Calculate(Body(planetClass, terraformable, isMapped: true, mass: row.MedianMass));
        var first = BodyValueCatalog.Calculate(Body(planetClass, terraformable, wasDiscovered: false, wasMapped: false,
            isMapped: true, mass: row.MedianMass));

        // + max(30%, 555 credits before the efficiency and first discovery bonuses); ± the table's rounding
        var expected = Math.Max(row.FssDss * 1.3, row.FssDss + 555 * 1.25);
        var expectedFirst = Math.Max(row.FssFirstDiscoveryDss * 1.3, row.FssFirstDiscoveryDss + 555 * 1.25 * 2.6);
        Assert.InRange(mapped, expected - 2, expected + 2);
        Assert.InRange(first, expectedFirst - 4, expectedFirst + 4);
    }

    [Fact]
    public void Calculate_EarthlikeWorld_KnownValues()
    {
        const double median = 0.498039;
        Assert.Equal(270_290, BodyValueCatalog.Calculate(Body("Earthlike body", mass: median)));
        Assert.Equal(702_753, BodyValueCatalog.Calculate(Body("Earthlike body", wasDiscovered: false, mass: median)));
        Assert.Equal(1_464_068, BodyValueCatalog.Calculate(Body("Earthlike body", isMapped: true, mass: median)));
        Assert.Equal(4_224_870, BodyValueCatalog.Calculate(
            Body("Earthlike body", wasDiscovered: false, wasMapped: false, isMapped: true, mass: median)));
    }

    [Fact]
    public void Calculate_FirstMappedOnly_GetsTheFirstMappedBonus()
    {
        var firstMapped = BodyValueCatalog.Calculate(Body("Earthlike body", wasMapped: false, isMapped: true, mass: 0.498039));

        Assert.Equal(3_555_753, firstMapped);
        Assert.True(firstMapped > BodyValueCatalog.Calculate(Body("Earthlike body", isMapped: true, mass: 0.498039)));
    }

    [Fact]
    public void Calculate_UsesTheBodysMass()
    {
        Assert.Equal(283_629, BodyValueCatalog.Calculate(Body("Earthlike body", mass: 1.0)));
        Assert.Equal(255_418, BodyValueCatalog.Calculate(Body("Earthlike body", mass: 0.2)));
    }

    [Fact]
    public void Calculate_MissingMass_UsesTheMedianMass()
        => Assert.Equal(270_290, BodyValueCatalog.Calculate(Body("Earthlike body", mass: null)));

    [Fact]
    public void Calculate_InefficientMapping_LosesTheBonus()
    {
        var efficient = BodyValueCatalog.Calculate(
            Body("Earthlike body", wasDiscovered: false, wasMapped: false, isMapped: true, mass: 0.498039));
        var inefficient = BodyValueCatalog.Calculate(
            Body("Earthlike body", wasDiscovered: false, wasMapped: false, isMapped: true, efficient: false, mass: 0.498039));

        Assert.Equal(3_379_896, inefficient);
        Assert.InRange(inefficient, efficient / 1.25 - 1, efficient / 1.25 + 1);
    }

    [Fact]
    public void Calculate_EfficiencyFlagIsIgnoredForUnmappedBodies()
        => Assert.Equal(270_290, BodyValueCatalog.Calculate(Body("Earthlike body", efficient: false)));

    // Same formula as the host's voice announcement and session values
    [Fact]
    public void Calculate_MatchesTheHostFormula()
    {
        foreach (var row in Rows())
        {
            var planetClass = (string)row[0];
            var terraformable = (bool)row[1];
            foreach (var mass in new[] { 0.003, 0.2, 0.5, 1, 7, 476, 2615 })
            foreach (var (first, firstMapped) in new[] { (true, true), (false, true), (false, false) })
            foreach (var mapped in new[] { false, true })
            {
                var body = Body(planetClass, terraformable, wasDiscovered: !first, wasMapped: !firstMapped,
                    isMapped: mapped, mass: mass);
                Assert.Equal(
                    BodyValues.Planet(planetClass, terraformable, mass, first, mapped, mapped && firstMapped),
                    BodyValueCatalog.Calculate(body));
            }
        }
    }

    [Fact]
    public void Calculate_UnknownClass_IsZero()
        => Assert.Equal(0, BodyValueCatalog.Calculate(Body("Unknown body", isMapped: true)));

    [Theory]
    [InlineData("Water world", true, "Water World (TF)")]
    [InlineData("Water world", false, "Water World")]
    [InlineData("Icy body", true, "Icy Body")]
    [InlineData("Something new", false, "Something new")]
    public void DisplayName_MarksTerraformableRows(string planetClass, bool terraformable, string expected)
        => Assert.Equal(expected, BodyValueCatalog.DisplayName(Body(planetClass, terraformable)));

    [Theory]
    [InlineData(ScanKind.Fss, "FSS")]
    [InlineData(ScanKind.FssFirstDiscovery, "FSS+FD")]
    [InlineData(ScanKind.FssDss, "FSS+DSS")]
    [InlineData(ScanKind.FssFirstDiscoveryDss, "FSS+FD+DSS")]
    public void Label_IsShortAndDescribeIsNotEmpty(ScanKind kind, string label)
    {
        Assert.Equal(label, BodyValueCatalog.Label(kind));
        Assert.False(string.IsNullOrWhiteSpace(BodyValueCatalog.Describe(kind)));
    }

    [Fact]
    public void Describe_Body_SaysWhenFirstMapped()
    {
        Assert.Equal("Scanned and mapped, first mapped (not first discovered)",
            BodyValueCatalog.Describe(Body("Rocky body", wasMapped: false, isMapped: true)));
        Assert.Equal(BodyValueCatalog.Describe(ScanKind.FssDss),
            BodyValueCatalog.Describe(Body("Rocky body", isMapped: true)));
        Assert.Equal(BodyValueCatalog.Describe(ScanKind.FssFirstDiscoveryDss),
            BodyValueCatalog.Describe(Body("Rocky body", wasDiscovered: false, wasMapped: false, isMapped: true)));
    }
}
