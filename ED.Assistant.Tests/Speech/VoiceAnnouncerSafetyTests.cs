using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Safety;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Speech;

/// <summary>Valuable planets and the safety warnings reach the voice, worded by Settings → Voice.</summary>
public sealed class VoiceAnnouncerSafetyTests
{
    private const string System = "Byeia Aod ZB-F c11-8";

    private sealed class RecordingSpeech : ISpeechService
    {
        public List<(string Text, SpeechPriority Priority)> Said { get; } = [];
        public bool IsEnabled => true;
        public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Said.Add((text, priority));
        public void StopAll() { }
    }

    private readonly RecordingSpeech _speech = new();
    private VoiceSettings _settings = new();

    private VoiceAnnouncer Create() => new(_speech, () => _settings);

    private static BodyValueAlert Earthlike(bool first = true, bool mapped = false) =>
        new(1, 3, System + " 3", "Earth-like world", 4_433_370, first, mapped);

    [Fact]
    public async Task ValuableBody_SaysWhatAndHowMuch()
    {
        await Create().AnnounceAsync(Earthlike(), System);

        var said = Assert.Single(_speech.Said);
        Assert.Equal("body 3, Earth-like world. About 4.4 million credits if mapped. First discovery.", said.Text);
        Assert.Equal(SpeechPriority.Normal, said.Priority);
    }

    [Theory]
    [InlineData(false, false, "Not mapped yet.")]
    [InlineData(false, true, "Already mapped.")]
    public async Task ValuableBody_SaysWhetherSomeoneWasThere(bool first, bool mapped, string discovery)
    {
        await Create().AnnounceAsync(Earthlike(first, mapped), System);

        Assert.EndsWith(discovery, Assert.Single(_speech.Said).Text);
    }

    [Fact]
    public async Task ValuableBody_IsSaidOncePerBody()
    {
        var voice = Create();

        await voice.AnnounceAsync(Earthlike(), System);
        await voice.AnnounceAsync(Earthlike(), System);

        Assert.Single(_speech.Said);
    }

    [Fact]
    public async Task HighGravity_SaysTheBodyAndItsGravity_Once()
    {
        var voice = Create();
        var alert = new HighGravityAlert(1, 6, System + " 6 a", 2.396);

        await voice.AnnounceAsync(alert, System);
        await voice.AnnounceAsync(alert, System);

        var said = Assert.Single(_speech.Said);
        Assert.Equal("High gravity. body 6 a is 2.4 g.", said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Fact]
    public async Task HighGravity_CanSayTheSystem()
    {
        _settings = new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [VoiceTemplates.HighGravity] = "{body} in {system}: {gravity}." }
        };

        await Create().AnnounceAsync(new HighGravityAlert(1, 6, System + " 6 a", 2.396), System);

        Assert.Equal($"body 6 a in {System}: 2.4 g.", Assert.Single(_speech.Said).Text);
    }

    [Fact]
    public async Task PlayerInterdiction_SaysWho()
    {
        await Create().AnnounceAsync(new PlayerInterdictionAlert(1, "Jameson", false), System);

        Assert.Equal("Interdicted by commander Jameson.", Assert.Single(_speech.Said).Text);
    }

    [Theory]
    [InlineData(SafetyWarning.Overheating, "Warning: overheating.")]
    [InlineData(SafetyWarning.Interdiction, "Interdiction attempt.")]
    [InlineData(SafetyWarning.LowFuel, "Fuel below 25 percent.")]
    public void Warn_SaysTheWarning(SafetyWarning warning, string text)
    {
        Create().Warn(warning);

        var said = Assert.Single(_speech.Said);
        Assert.Equal(text, said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Fact]
    public void Warn_CanBeMuted()
    {
        _settings = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.Overheating] };

        Create().Warn(SafetyWarning.Overheating);

        Assert.Empty(_speech.Said);
    }
}
