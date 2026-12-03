using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;

namespace ED.Assistant.Tests.Settings;

public sealed class SettingsStorageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ed-settings-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Load_ConfigWithTheRemovedDockPosition_StillLoads()
    {
        // Written by versions with the dock: the sidebar replaced it, the key is just ignored now
        var path = Path.Combine(_folder, "config.json");
        await File.WriteAllTextAsync(path, """
            {
              "LogFolder": "C:\\Journals",
              "IsAutoWatchEnable": true,
              "ReadLogsForDays": 7,
              "DockPosition": "Left"
            }
            """);

        var settings = await new SettingsStorage().LoadAsync(path);

        Assert.Equal("C:\\Journals", settings.LogFolder);
        Assert.True(settings.IsAutoWatchEnable);
        Assert.Equal(7, settings.ReadLogsForDays);
    }

    [Fact]
    public async Task Load_OlderConfig_ShowsPredictionsAndMutesNothing()
    {
        var path = Path.Combine(_folder, "config.json");
        await File.WriteAllTextAsync(path, """
            { "HideExcludedSignals": true, "Voice": { "Enabled": true } }
            """);

        var settings = await new SettingsStorage().LoadAsync(path);

        Assert.True(settings.HideExcludedSignals);
        Assert.False(settings.HidePartialPredictions);
        Assert.Null(settings.Voice.MutedAnnouncements);
    }

    [Fact]
    public async Task SaveAndLoad_KeepHiddenPredictionsAndMutedAnnouncements()
    {
        var path = Path.Combine(_folder, "config.json");
        var storage = new SettingsStorage();

        await storage.SaveAsync(path, new AppSettings
        {
            HidePartialPredictions = true,
            Voice = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.FirstSample, VoiceTemplates.FirstFootfall] }
        });
        var settings = await storage.LoadAsync(path);

        Assert.True(settings.HidePartialPredictions);
        Assert.Equal(new[] { VoiceTemplates.FirstSample, VoiceTemplates.FirstFootfall }, settings.Voice.MutedAnnouncements);
    }

    [Fact]
    public async Task Save_NoLongerWritesADockPosition()
    {
        var path = Path.Combine(_folder, "config.json");

        await new SettingsStorage().SaveAsync(path, new());

        Assert.DoesNotContain("DockPosition", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }
}
