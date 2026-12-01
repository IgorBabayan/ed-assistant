using ED.Assistant.Application.Settings;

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
    public async Task Save_NoLongerWritesADockPosition()
    {
        var path = Path.Combine(_folder, "config.json");

        await new SettingsStorage().SaveAsync(path, new());

        Assert.DoesNotContain("DockPosition", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }
}
