using ED.Assistant.Domain.Types;

namespace ED.Assistant.Tests.Domain;

public class SmartEnumTests
{
    [Fact]
    public void ScanType_ComparesWithStringsOrdinally()
    {
        Assert.True(ScanType.Sample == "Sample");
        Assert.True("Sample" == ScanType.Sample);
        Assert.False(ScanType.Sample == "sample");
        Assert.True(ScanType.Log != "Sample");
        Assert.False(ScanType.Sample == (string?)null);
        Assert.Equal("Analyse", ScanType.Analyse.ToString());
        Assert.Equal("Detailed", (string)ScanType.Detailed);
    }

    [Fact]
    public void ScanType_EqualityIsConsistent()
    {
        Assert.True(ScanType.Sample.Equals((object)"Sample"));
        Assert.False(ScanType.Sample.Equals(ScanType.Log));
        Assert.False(ScanType.Sample.Equals((object?)null));
        Assert.Equal(StringComparer.Ordinal.GetHashCode("Sample"), ScanType.Sample.GetHashCode());
    }

    [Fact]
    public void ParentType_ComparesWithStringsOrdinally()
    {
        Assert.True("Null" == ParentType.Null);
        Assert.True(ParentType.Star == "Star");
        Assert.False(ParentType.BaryCentre == "barycentre");
        Assert.True(ParentType.Star != ParentType.Null);
        Assert.Equal("BaryCentre", ParentType.BaryCentre.ToString());
    }
}
