using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

public class DashboardSignalsBuilderTests
{
    [Theory]
    [InlineData("$SAA_SignalType_Biological;", "Biological", "Biological", SignalTags.Biological)]
    [InlineData("$SAA_SignalType_Biological;", "", "Biological", SignalTags.Biological)]
    [InlineData("$SAA_SignalType_Geological;", "Geological", "Geological", SignalTags.Geological)]
    [InlineData("$SAA_SignalType_Guardian;", "", "Guardian", SignalTags.Guardian)]
    [InlineData("$SAA_SignalType_Something;", "", "Something", SignalTags.Other)]
    [InlineData("LowTemperatureDiamond", "", "Low Temperature Diamond", SignalTags.Hotspot)]
    [InlineData("Painite", "Painite", "Painite", SignalTags.Hotspot)]
    public void DescribeBodySignal_MapsLabelAndTag(string typeId, string name, string label, string tag)
    {
        var result = DashboardSignalsBuilder.DescribeBodySignal(new SignalItem { TypeId = typeId, Name = name });

        Assert.Equal(label, result.Label);
        Assert.Equal(tag, result.Tag);
    }

    [Theory]
    [InlineData("Bacterium", "$Codex_Ent_Bacterial_Genus_Name;", "Bacterium")]
    [InlineData(null, "$Codex_Ent_Bacterial_Genus_Name;", "Codex Ent Bacterial Genus Name")]
    [InlineData("  ", "Plain", "Plain")]
    public void Text_PrefersLocalisedValue(string? localised, string raw, string expected)
        => Assert.Equal(expected, DashboardSignalsBuilder.Text(localised, raw));

    [Fact]
    public void Build_WithoutCurrentSystem_IsEmpty()
        => Assert.Empty(DashboardSignalsBuilder.Build(new JournalState(), DateTime.UtcNow));
}
