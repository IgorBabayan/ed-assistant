using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Speech;

/// <summary>In-game events reach the chosen voice (they used to be shown as toasts only).</summary>
public sealed class VoiceAnnouncerTests
{
    private sealed class RecordingSpeech : ISpeechService
    {
        public List<(string Text, SpeechPriority Priority)> Said { get; } = [];
        public bool IsEnabled => true;
        public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Said.Add((text, priority));
        public void StopAll() { }
    }

    [Theory]
    [InlineData(1, "Bacterium Aurasus. First sample logged, two more to go.")]
    [InlineData(2, "Bacterium Aurasus. Second sample, one more to go.")]
    [InlineData(3, "Bacterium Aurasus analysed. All three samples collected.")]
    public void Sample_SaysTheProgress(int samples, string text)
    {
        var speech = new RecordingSpeech();

        new VoiceAnnouncer(speech).Sample(new SampleAlert(1, 5, "Bacterium Aurasus", samples));

        var said = Assert.Single(speech.Said);
        Assert.Equal(text, said.Text);
        Assert.Equal(samples == 3 ? SpeechPriority.High : SpeechPriority.Normal, said.Priority);
    }

    [Fact]
    public void BiologicalSignals_UseTheShortBodyName()
    {
        var speech = new RecordingSpeech();
        var voice = new VoiceAnnouncer(speech);

        voice.BiologicalSignals(new BioAlert(1, 4, "Byeia Aod ZB-F c11-8 2 a", 3, null), "Byeia Aod ZB-F c11-8");
        voice.BiologicalSignals(new BioAlert(1, 4, "Byeia Aod ZB-F c11-8 3", 1, ["Bacterium", "Stratum"]), "Byeia Aod ZB-F c11-8");

        Assert.Equal(new[]
        {
            "3 biological signals on body 2 a.",
            "1 biological signal on body 3: Bacterium, Stratum."
        }, speech.Said.Select(s => s.Text));
    }

    [Theory]
    [InlineData("Sol 3", "Sol", "body 3")]
    [InlineData("Earth", "Sol", "Earth")]
    [InlineData("Sol", "Sol", "Sol")]
    [InlineData("Byeia Aod 2", null, "Byeia Aod 2")]
    [InlineData("", "Sol", "an unknown body")]
    public void SpokenBodyName(string body, string? system, string spoken)
        => Assert.Equal(spoken, VoiceAnnouncer.SpokenBodyName(body, system));

    [Fact]
    public async Task Sample_IsSpokenByTheEngineChosenInSettings()
    {
        var engine = new FakeSpeechEngine("windows");
        using var speech = new SpeechService([engine], () => new VoiceSettings { Enabled = true, EngineId = "windows" });

        new VoiceAnnouncer(speech).Sample(new SampleAlert(1, 5, "Stratum Tectonicas", 2));
        await engine.WaitFinishedAsync();

        Assert.Equal("Stratum Tectonicas. Second sample, one more to go.", Assert.Single(engine.Spoken).Text);
    }

    [Fact]
    public void VoiceOff_SaysNothing()
    {
        var engine = new FakeSpeechEngine("windows");
        using var speech = new SpeechService([engine], () => new VoiceSettings { Enabled = false });

        new VoiceAnnouncer(speech).Sample(new SampleAlert(1, 5, "Stratum Tectonicas", 3));

        Assert.False(speech.IsEnabled);
        Assert.Empty(engine.Spoken);
    }
}
