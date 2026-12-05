using System.IO.Compression;
using System.Text;
using ED.Assistant.Application.Settings;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Settings;

/// <summary>Settings backup: what goes in the zip, what a restore accepts, and putting it in place at start.</summary>
public sealed class SettingsBackupTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ed-assistant-backup-");

    public void Dispose() => _root.Delete(recursive: true);

    private string Config => Path.Combine(_root.FullName, "config");
    private string PluginData => Path.Combine(_root.FullName, "plugins", "_data");

    private SettingsBackup Backup() => new(Config, PluginData);

    private void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void SeedSettings()
    {
        Write(Path.Combine(Config, "config.json"), """{"LogFolder":"D:\\Journals"}""");
        Write(Path.Combine(Config, "sidebar.json"), """{"IsCollapsed":true}""");
        Write(Path.Combine(Config, "sessions.json"), "[]");                     // history: not a setting
        Write(Path.Combine(Config, "galnet.json"), "[]");                       // cache: not a setting
        Write(Path.Combine(PluginData, "market-connector", "settings.EddnSettings.json"), """{"SendSystemData":true}""");
        Write(Path.Combine(PluginData, "market-connector", "frontier-token.json"), "{}"); // sign-in: never backed up
        Write(Path.Combine(PluginData, "market-connector", "eddn-queue.json"), "[]");
    }

    private static async Task<MemoryStream> ZipAsync(params (string Name, string Content)[] entries)
    {
        var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                await using var stream = archive.CreateEntry(name).Open();
                await stream.WriteAsync(Encoding.UTF8.GetBytes(content));
            }
        }
        zip.Position = 0;
        return zip;
    }

    private const string Manifest = """{"app":"ED Assistant","format":1}""";

    [Fact]
    public async Task Backup_HoldsTheSettingsOnly()
    {
        SeedSettings();
        using var zip = new MemoryStream();

        var count = await Backup().WriteAsync(zip);

        Assert.Equal(3, count);
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        Assert.Equal(
            new[] { SettingsBackup.ManifestName, "app/config.json", "app/sidebar.json", "plugins/market-connector/settings.EddnSettings.json" }
                .Order(StringComparer.Ordinal).ToArray(),
            archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Restore_ThenNextStart_PutsTheFilesBack()
    {
        SeedSettings();
        using var zip = new MemoryStream();
        await Backup().WriteAsync(zip);

        // Settings changed since the backup
        Write(Path.Combine(Config, "config.json"), """{"LogFolder":"E:\\Other"}""");
        File.Delete(Path.Combine(PluginData, "market-connector", "settings.EddnSettings.json"));

        zip.Position = 0;
        Assert.Equal(3, await Backup().StageRestoreAsync(zip));
        // Nothing changes until the next start
        Assert.Contains("E:", File.ReadAllText(Path.Combine(Config, "config.json")));

        Assert.Equal(3, SettingsBackup.ApplyPending(Config, PluginData));

        Assert.Contains("D:", File.ReadAllText(Path.Combine(Config, "config.json")));
        Assert.True(File.Exists(Path.Combine(PluginData, "market-connector", "settings.EddnSettings.json")));
        Assert.False(Directory.Exists(Path.Combine(Config, SettingsBackup.PendingFolder)));
        Assert.Equal(0, SettingsBackup.ApplyPending(Config, PluginData)); // only once
    }

    [Fact]
    public async Task Restore_NotAZip_IsRefused()
    {
        using var notZip = new MemoryStream(Encoding.UTF8.GetBytes("hello"));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Backup().StageRestoreAsync(notZip));
        Assert.Equal("This isn't a .zip file.", error.Message);
    }

    [Fact]
    public async Task Restore_OtherZip_IsRefused()
    {
        using var zip = await ZipAsync(("readme.txt", "hi"));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Backup().StageRestoreAsync(zip));
        Assert.Equal("This .zip isn't an ED Assistant settings backup.", error.Message);
    }

    [Theory]
    [InlineData("app/../../evil.json")]
    [InlineData("plugins/../settings.X.json")]
    [InlineData("plugins/market-connector/frontier-token.json")]
    [InlineData("app/sessions.json")]
    public async Task Restore_FilesItDoesntRestore_AreRefused_AndNothingIsWritten(string name)
    {
        using var zip = await ZipAsync((SettingsBackup.ManifestName, Manifest), ("app/config.json", "{}"), (name, "{}"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Backup().StageRestoreAsync(zip));

        Assert.False(Directory.Exists(Path.Combine(Config, SettingsBackup.PendingFolder)));
    }

    [Fact]
    public async Task Restore_DamagedFile_IsRefused()
    {
        using var zip = await ZipAsync((SettingsBackup.ManifestName, Manifest), ("app/config.json", "{not json"));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Backup().StageRestoreAsync(zip));
        Assert.Equal("app/config.json in the backup is damaged.", error.Message);
    }

    [Fact]
    public async Task Restore_NewerFormat_IsRefused()
    {
        using var zip = await ZipAsync((SettingsBackup.ManifestName, """{"app":"ED Assistant","format":99}"""), ("app/config.json", "{}"));

        await Assert.ThrowsAsync<InvalidDataException>(() => Backup().StageRestoreAsync(zip));
    }

    [Theory]
    [InlineData("app/config.json", true)]
    [InlineData("app/overlay.json", true)]
    [InlineData("plugins/explorer/settings.ExplorerSettings.json", true)]
    [InlineData("plugins/./settings.X.json", false)]
    [InlineData("plugins/explorer/settings.X.json.exe", false)]
    [InlineData("config.json", false)]
    public void OnlyKnownSettingsFiles_AreRestored(string entry, bool restored) =>
        Assert.Equal(restored, SettingsBackup.TargetOf(entry) is not null);

    [Fact]
    public async Task ViewModel_SaysWhatHappened()
    {
        SeedSettings();
        var vm = new BackupSettingsViewModel(Backup());
        using var zip = new MemoryStream();

        await vm.BackupAsync(zip);
        Assert.Equal("Backed up 3 settings files.", vm.Result);
        Assert.False(vm.IsError);

        zip.Position = 0;
        await vm.RestoreAsync(zip);
        Assert.Equal("3 settings files restored. Restart ED Assistant to use them.", vm.Result);
        Assert.True(vm.NeedsRestart);

        using var bad = new MemoryStream(Encoding.UTF8.GetBytes("nope"));
        await vm.RestoreAsync(bad);
        Assert.True(vm.IsError);
        Assert.Equal("This isn't a .zip file.", vm.Result);
    }

    [Fact]
    public void ViewModel_SuggestsADatedFileName() =>
        Assert.Equal("ED-Assistant-settings-2026-12-05.zip", BackupSettingsViewModel.SuggestedFileName(new DateTime(2026, 12, 5)));
}
