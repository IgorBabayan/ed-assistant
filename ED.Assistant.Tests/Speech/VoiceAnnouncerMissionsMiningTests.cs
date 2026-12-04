using ED.Assistant.Application.Notifications;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;
using ED.Assistant.Tests.Mining;

namespace ED.Assistant.Tests.Speech;

/// <summary>Missions about to expire and good prospects reach the voice, worded by Settings → Voice.</summary>
public sealed class VoiceAnnouncerMissionsMiningTests
{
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

    [Fact]
    public void MissionExpiring_SaysWhatWhereAndWhen()
    {
        var mission = new Mission(1, "Deliver 12 units of Gold", "", "Sol", "", null, 1_200_000);

        Create().MissionExpiring(mission, TimeSpan.FromMinutes(45));

        var said = Assert.Single(_speech.Said);
        Assert.Equal("Deliver 12 units of Gold expires in 45 minutes. Destination Sol.", said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Fact]
    public void MissionExpiring_CanBeMuted()
    {
        _settings = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.MissionExpiring] };

        Create().MissionExpiring(new Mission(1, "M", "", "Sol", "", null, 0), TimeSpan.FromMinutes(10));

        Assert.Empty(_speech.Said);
    }

    [Fact]
    public async Task Motherlode_IsSaidWithHighPriority()
    {
        await Create().AnnounceAsync(new ProspectAlert(1, MiningStatsTests.Read(MiningStatsTests.Motherlode)), "Sol");

        var said = Assert.Single(_speech.Said);
        Assert.Equal("Motherlode. Alexandrite core, material content medium.", said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Fact]
    public async Task ValuableProspect_SaysTheMaterialAndPercent()
    {
        await Create().AnnounceAsync(new ProspectAlert(1, MiningStatsTests.Read(MiningStatsTests.Platinum)), "Sol");

        var said = Assert.Single(_speech.Said);
        Assert.Equal("Platinum 32 percent. Material content high.", said.Text);
        Assert.Equal(SpeechPriority.Normal, said.Priority);
    }

    [Fact]
    public async Task ReworkedTemplate_IsUsed()
    {
        _settings = new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [VoiceTemplates.MiningProspect] = "{material}! {remaining} left" }
        };

        await Create().AnnounceAsync(new ProspectAlert(1, MiningStatsTests.Read(MiningStatsTests.Platinum)), "Sol");

        Assert.Equal("Platinum! 100 percent left", Assert.Single(_speech.Said).Text);
    }

    [Theory]
    [InlineData(0.2, "less than a minute")]
    [InlineData(1.0, "1 minute")]
    [InlineData(45.0, "45 minutes")]
    [InlineData(60.0, "1 hour")]
    [InlineData(125.0, "2 hours 5 minutes")]
    public void SpokenDuration(double minutes, string text) =>
        Assert.Equal(text, VoiceAnnouncer.SpokenDuration(TimeSpan.FromMinutes(minutes)));
}
