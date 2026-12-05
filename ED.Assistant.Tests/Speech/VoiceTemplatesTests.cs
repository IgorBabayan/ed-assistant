using ED.Assistant.Domain.Config;

namespace ED.Assistant.Tests.Speech;

public sealed class VoiceTemplatesTests
{
    [Fact]
    public void Render_ReplacesKnownPlaceholders_AnyCase()
        => Assert.Equal("Stratum at 500 metres, {unknown}",
            VoiceTemplates.Render(" {Genus} at {distance}, {unknown} ", new Dictionary<string, string>
            {
                ["genus"] = "Stratum",
                ["distance"] = "500 metres"
            }));

    [Fact]
    public void TextOf_FallsBackToTheDefault()
    {
        Assert.Equal(VoiceTemplates.Get(VoiceTemplates.FirstFootfall).Default, VoiceTemplates.TextOf(null, VoiceTemplates.FirstFootfall));
        Assert.Equal("", VoiceTemplates.TextOf(new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [VoiceTemplates.FirstFootfall] = "" }
        }, VoiceTemplates.FirstFootfall));
    }

    [Fact]
    public void EveryTemplate_UsesOnlyItsPlaceholders_AndHasExamples()
    {
        Assert.Equal(18, VoiceTemplates.All.Count);
        Assert.Equal(VoiceTemplates.All.Count, VoiceTemplates.All.Select(t => t.Key).Distinct().Count());

        foreach (var template in VoiceTemplates.All)
        {
            var rendered = VoiceTemplates.Render(template.Default, template.Example);
            Assert.DoesNotContain("{", rendered);
            Assert.All(template.Placeholders, p => Assert.True(template.Example.ContainsKey(p), $"{template.Key}: no example for {{{p}}}"));
        }
    }

    [Fact]
    public void EveryCategory_HasAnnouncements_AndATitle()
    {
        foreach (var category in Enum.GetValues<VoiceTemplateCategory>())
        {
            Assert.Contains(VoiceTemplates.All, t => t.Category == category);
            Assert.False(string.IsNullOrWhiteSpace(VoiceTemplates.TitleOf(category)));
        }
    }

    [Theory]
    [InlineData(VoiceTemplates.FirstSample, VoiceTemplateCategory.Exobiology)]
    [InlineData(VoiceTemplates.ClearToSample, VoiceTemplateCategory.Exobiology)]
    [InlineData(VoiceTemplates.UndiscoveredSystem, VoiceTemplateCategory.Exploration)]
    [InlineData(VoiceTemplates.MiningProspect, VoiceTemplateCategory.Exploration)]
    [InlineData(VoiceTemplates.FuelLow, VoiceTemplateCategory.Navigation)]
    [InlineData(VoiceTemplates.Interdiction, VoiceTemplateCategory.Navigation)]
    [InlineData(VoiceTemplates.Overheating, VoiceTemplateCategory.General)]
    [InlineData(VoiceTemplates.MissionExpiring, VoiceTemplateCategory.General)]
    public void Templates_AreGroupedByWhatTheyAreAbout(string key, VoiceTemplateCategory category)
    {
        Assert.Equal(category, VoiceTemplates.Get(key).Category);
    }

    [Fact]
    public void SampleTemplates_SayTheColonyRange()
    {
        Assert.Contains("{distance}", VoiceTemplates.Get(VoiceTemplates.FirstSample).Default);
        Assert.Contains("{distance}", VoiceTemplates.Get(VoiceTemplates.SecondSample).Default);
    }

    [Fact]
    public void IsMuted_OnlyTheListedAnnouncements()
    {
        var settings = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.FirstFootfall] };

        Assert.True(VoiceTemplates.IsMuted(settings, VoiceTemplates.FirstFootfall));
        Assert.False(VoiceTemplates.IsMuted(settings, VoiceTemplates.FirstSample));
        Assert.False(VoiceTemplates.IsMuted(new VoiceSettings(), VoiceTemplates.FirstFootfall));
        Assert.False(VoiceTemplates.IsMuted(null, VoiceTemplates.FirstFootfall));
    }

    [Fact]
    public void SpokenTextOf_IsEmptyWhenMuted_AndTheWordingOtherwise()
    {
        var settings = new VoiceSettings
        {
            MutedAnnouncements = [VoiceTemplates.FirstFootfall],
            Templates = new Dictionary<string, string> { [VoiceTemplates.FirstSample] = "One down" }
        };

        Assert.Equal("", VoiceTemplates.SpokenTextOf(settings, VoiceTemplates.FirstFootfall));
        Assert.Equal("One down", VoiceTemplates.SpokenTextOf(settings, VoiceTemplates.FirstSample));
        Assert.Equal(VoiceTemplates.Get(VoiceTemplates.SecondSample).Default,
            VoiceTemplates.SpokenTextOf(settings, VoiceTemplates.SecondSample));
    }

    [Fact]
    public void DataAtRisk_SaysTheHullAndTheValue()
        => Assert.Equal("Hull at 40 percent. 120 million credits of unsold organic data on board.",
            VoiceTemplates.Render(VoiceTemplates.Get(VoiceTemplates.DataAtRisk).Default,
                VoiceTemplates.Get(VoiceTemplates.DataAtRisk).Example));

    [Fact]
    public void FuelLow_SaysTheJumpsLeft()
        => Assert.Equal("Low fuel. Enough for 2 jumps, next scoopable star in 4 jumps.",
            VoiceTemplates.Render(VoiceTemplates.Get(VoiceTemplates.FuelLow).Default,
                VoiceTemplates.Get(VoiceTemplates.FuelLow).Example));

    [Fact]
    public void ClearToSample_NamesTheSpecies()
        => Assert.Equal("Clear to sample Stratum Tectonicas.",
            VoiceTemplates.Render(VoiceTemplates.Get(VoiceTemplates.ClearToSample).Default,
                VoiceTemplates.Get(VoiceTemplates.ClearToSample).Example));
}
