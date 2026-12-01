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
        Assert.Equal(5, VoiceTemplates.All.Count);
        Assert.Equal(VoiceTemplates.All.Count, VoiceTemplates.All.Select(t => t.Key).Distinct().Count());

        foreach (var template in VoiceTemplates.All)
        {
            var rendered = VoiceTemplates.Render(template.Default, template.Example);
            Assert.DoesNotContain("{", rendered);
            Assert.All(template.Placeholders, p => Assert.True(template.Example.ContainsKey(p), $"{template.Key}: no example for {{{p}}}"));
        }
    }

    [Fact]
    public void SampleTemplates_SayTheColonyRange()
    {
        Assert.Contains("{distance}", VoiceTemplates.Get(VoiceTemplates.FirstSample).Default);
        Assert.Contains("{distance}", VoiceTemplates.Get(VoiceTemplates.SecondSample).Default);
    }
}
