using ED.Assistant.Domain.Mining;
using ED.Assistant.Presentation.Helpers.Mining;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Mining;

public sealed class MiningDisplayTests
{
    private static readonly DateTime Start = MiningStatsTests.Start;

    private static MiningStats Session() => MiningStats.Empty
        .WithLimpets(12)
        .WithLaunch("Prospector")
        .WithProspect(MiningStatsTests.Read(MiningStatsTests.Platinum))
        .WithRefined(Start.AddMinutes(1), "Platinum")
        .WithRefined(Start.AddMinutes(2), "Platinum")
        .WithRefined(Start.AddMinutes(3), "Painite");

    [Fact]
    public void Empty_WithoutAnyMining()
    {
        Assert.Same(MiningDisplay.Empty, MiningDisplay.From(MiningStats.Empty, Start));
        Assert.False(MiningDisplay.Empty.HasActivity);
        Assert.False(MiningDisplay.Empty.HasProspect);
    }

    [Fact]
    public void From_FillsTheTilesAndLists()
    {
        var display = MiningDisplay.From(Session(), Start.AddMinutes(30));

        Assert.True(display.HasActivity);
        Assert.Equal("3 t", display.Refined);
        Assert.Equal("6 t/h", display.Rate);
        Assert.Equal("1", display.Prospected);
        Assert.Equal("11", display.Limpets);
        Assert.Equal("1 prospector · 0 collectors", display.Launched);
        Assert.Equal("Platinum 32.3%", display.LastProspectHeadline);
        Assert.Equal("Content high · 100% left", display.LastProspectDetails);
        Assert.True(display.LastProspectIsGood);
        Assert.Equal(3, display.ProspectMaterials.Count);
        Assert.Equal(new[] { "Platinum", "Painite" }, display.RefinedMaterials.Select(r => r.Name));
        Assert.Equal(100, display.RefinedMaterials[0].Share);
        Assert.Equal(50, display.RefinedMaterials[1].Share);
        Assert.True(display.HasRefined);
    }

    [Fact]
    public void Headline_PrefersTheMotherlode_ThenTheValuableMaterial()
    {
        Assert.Equal("Motherlode: Alexandrite", MiningDisplay.Headline(MiningStatsTests.Read(MiningStatsTests.Motherlode)));
        // No valuable one in good proportion: still the best valuable, so the miner sees why it's not announced
        Assert.Equal("Gold 9%", MiningDisplay.Headline(MiningStatsTests.Read(MiningStatsTests.Dull)));
    }

    [Fact]
    public void Prospected_CountsMotherlodes()
    {
        var stats = Session().WithProspect(MiningStatsTests.Read(MiningStatsTests.Motherlode));

        Assert.Equal("2 · 1 motherlode", MiningDisplay.From(stats, Start).Prospected);
    }

    [Fact]
    public void Overlay_IsHiddenBeforeAnyMining() =>
        Assert.Null(MiningOverlaySection.Content(MiningStats.Empty.WithLimpets(30), Start));

    [Fact]
    public void Overlay_ShowsTheLastProspectAndTheTons()
    {
        var content = MiningOverlaySection.Content(Session(), Start.AddMinutes(30))!;

        Assert.Equal("MINING", content.Title);
        Assert.Equal("Platinum 32.3%", content.Headline);
        Assert.Equal(new[] { "Content high · 100% left", "Refined 3 t · 6 t/h", "Limpets 11 · prospected 1" }, content.Lines);
    }

    [Fact]
    public void Overlay_BeforeTheRateIsKnown_ShowsOnlyTheTons()
    {
        var content = MiningOverlaySection.Content(Session(), Start.AddMinutes(4))!;

        Assert.Contains("Refined 3 t", content.Lines);
    }
}
