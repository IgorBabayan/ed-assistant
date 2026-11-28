using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Valuation;

namespace ED.Assistant.Tests.Explorer;

public class BodyValueCatalogTests
{
    private static ExplorerBody Body(string planetClass, bool terraformable = false, bool wasDiscovered = true,
        bool wasMapped = true, bool isMapped = false, bool efficient = true) => new()
    {
        PlanetClass = planetClass,
        IsTerraformable = terraformable,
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
    [InlineData(true, false, true, ScanKind.FssDss)]   // first mapped only: no dedicated column
    [InlineData(false, false, true, ScanKind.FssFirstDiscoveryDss)]
    public void GetScanKind_FollowsDiscoveryAndMappingFlags(bool wasDiscovered, bool wasMapped, bool isMapped,
        ScanKind expected)
        => Assert.Equal(expected, BodyValueCatalog.GetScanKind(
            Body("Rocky body", wasDiscovered: wasDiscovered, wasMapped: wasMapped, isMapped: isMapped)));

    [Fact]
    public void Calculate_UsesTheColumnForTheScanKind()
    {
        Assert.Equal(270_290, BodyValueCatalog.Calculate(Body("Earthlike body")));
        Assert.Equal(702_753, BodyValueCatalog.Calculate(Body("Earthlike body", wasDiscovered: false)));
        Assert.Equal(1_126_206, BodyValueCatalog.Calculate(Body("Earthlike body", isMapped: true)));
        Assert.Equal(3_249_900, BodyValueCatalog.Calculate(
            Body("Earthlike body", wasDiscovered: false, wasMapped: false, isMapped: true)));
    }

    [Fact]
    public void Calculate_InefficientMapping_LosesTheBonus()
    {
        var value = BodyValueCatalog.Calculate(
            Body("Earthlike body", wasDiscovered: false, wasMapped: false, isMapped: true, efficient: false));

        Assert.Equal(2_599_920, value); // 3_249_900 / 1.25
    }

    [Fact]
    public void Calculate_EfficiencyFlagIsIgnoredForUnmappedBodies()
        => Assert.Equal(270_290, BodyValueCatalog.Calculate(Body("Earthlike body", efficient: false)));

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
}
