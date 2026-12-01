using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

public sealed class PluginInstallerTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-install-");

    private string Root => Path.Combine(_folder.FullName, "plugins");
    private string Downloads => Directory.CreateDirectory(Path.Combine(_folder.FullName, "downloads")).FullName;
    private string PluginFolder => Path.Combine(Root, Key);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task InstallAsync_NewPlugin_IsPlacedAndListed()
    {
        var catalog = PluginCatalog.Create(Root);
        var installer = new PluginInstaller(catalog);

        var outcome = await installer.InstallAsync(CreatePackage(Downloads, marker: "new"));

        Assert.Equal(PluginInstallResult.Installed, outcome.Result);
        Assert.Equal("new", File.ReadAllText(Path.Combine(PluginFolder, "marker.txt")));
        var plugin = Assert.Single(catalog.Installed);
        Assert.Same(outcome.Plugin, plugin);
        Assert.Equal(Key, plugin.Descriptor.Key);
        // Nothing is loaded into the running app: it loads after restart
        Assert.Equal(PluginLoadStatus.Disabled, plugin.Status);
        AssertNoLeftovers();
    }

    [Fact]
    public async Task InstallAsync_UpdateOfAPluginThatIsNotLoaded_ReplacesItsFilesAndKeepsItsData()
    {
        CreateInstalledPlugin(Root, marker: "old");
        File.WriteAllText(Path.Combine(PluginFolder, "obsolete.dll"), "old file");
        var data = Directory.CreateDirectory(Path.Combine(Root, "_data", "sample")).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), "{}");

        var catalog = PluginCatalog.Create(Root);
        var outcome = await new PluginInstaller(catalog).InstallAsync(CreatePackage(Downloads, marker: "new"));

        Assert.Equal(PluginInstallResult.Installed, outcome.Result);
        Assert.Equal("new", File.ReadAllText(Path.Combine(PluginFolder, "marker.txt")));
        Assert.False(File.Exists(Path.Combine(PluginFolder, "obsolete.dll")));
        Assert.True(File.Exists(Path.Combine(data, "settings.json")));
        Assert.Same(outcome.Plugin, Assert.Single(catalog.Installed));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task InstallAsync_UpdateOfALoadedPlugin_IsAppliedOnTheNextStart()
    {
        CreateInstalledPlugin(Root, marker: "running");
        var catalog = PluginCatalog.Create(Root);
        var running = Assert.Single(catalog.Installed);
        running.Status = PluginLoadStatus.Loaded;

        var outcome = await new PluginInstaller(catalog).InstallAsync(CreatePackage(Downloads, marker: "update"));

        Assert.Equal(PluginInstallResult.PendingRestart, outcome.Result);
        Assert.Same(running, outcome.Plugin);
        Assert.True(running.IsUpdatePending);
        // The running version stays untouched until then
        Assert.Equal("running", File.ReadAllText(Path.Combine(PluginFolder, "marker.txt")));

        PluginInstaller.ApplyPendingInstalls(Root);

        Assert.Equal("update", File.ReadAllText(Path.Combine(PluginFolder, "marker.txt")));
        Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.PendingFolder)));
        Assert.Equal(Key, Assert.Single(PluginCatalog.Create(Root).Installed).Descriptor.Key);
    }

    [Fact]
    public async Task InstallAsync_TwoUpdatesOfALoadedPlugin_KeepTheLatest()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        Assert.Single(catalog.Installed).Status = PluginLoadStatus.Loaded;
        var installer = new PluginInstaller(catalog);

        await installer.InstallAsync(CreatePackage(Downloads, marker: "first", fileName: "1.zip"));
        await installer.InstallAsync(CreatePackage(Downloads, marker: "second", fileName: "2.zip"));
        PluginInstaller.ApplyPendingInstalls(Root);

        Assert.Equal("second", File.ReadAllText(Path.Combine(PluginFolder, "marker.txt")));
    }

    [Fact]
    public async Task InstallAsync_PluginBeingRemoved_IsRefused()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        Assert.Single(catalog.Installed).IsRemovalPending = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new PluginInstaller(catalog).InstallAsync(CreatePackage(Downloads)));
    }

    [Fact]
    public async Task InstallAsync_InvalidPackage_ChangesNothing()
    {
        var catalog = PluginCatalog.Create(Root);
        var package = CreateZip(Downloads, new Dictionary<string, string?> { ["loose.dll"] = "dll" });

        await Assert.ThrowsAsync<InvalidDataException>(() => new PluginInstaller(catalog).InstallAsync(package));

        Assert.Empty(catalog.Installed);
        Assert.False(Directory.Exists(PluginFolder));
    }

    [Fact]
    public async Task InstallAsync_KeepsTheCatalogInDiscoveryOrder()
    {
        CreateInstalledPlugin(Root, key: "A.Plugin");
        CreateInstalledPlugin(Root, key: "C.Plugin");
        var catalog = PluginCatalog.Create(Root);

        await new PluginInstaller(catalog).InstallAsync(CreatePackage(Downloads, key: "B.Plugin"));

        Assert.Equal(new[] { "A.Plugin", "B.Plugin", "C.Plugin" }, catalog.Installed.Select(p => p.Descriptor.Key));
    }

    [Fact]
    public void ApplyPendingInstalls_WithoutPendingUpdates_DoesNothing()
    {
        PluginInstaller.ApplyPendingInstalls(Root);

        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void ApplyPendingInstalls_RemovesInterruptedStaging()
    {
        var staging = Directory.CreateDirectory(Path.Combine(Root, PluginInstaller.StagingFolder, "abc")).FullName;
        File.WriteAllText(Path.Combine(staging, "half.dll"), "partial");

        PluginInstaller.ApplyPendingInstalls(Root);

        Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.StagingFolder)));
    }

    [Fact]
    public void Discover_SkipsTheHostsOwnFolders()
    {
        CreateInstalledPlugin(Root);
        // Folders shaped like plugins, but owned by the host
        foreach (var reserved in new[] { "_data", PluginInstaller.PendingFolder, PluginInstaller.StagingFolder })
            CreateInstalledPlugin(Root, key: reserved);

        var discovered = PluginLoader.Discover(Root);

        Assert.Equal(Key, Assert.Single(discovered).Key);
    }

    private void AssertNoLeftovers()
    {
        Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.StagingFolder)));
        Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.PendingFolder)));
    }
}
