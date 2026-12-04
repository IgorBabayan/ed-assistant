using System.Text.Json;
using ED.Assistant.Application.Updates;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

public sealed class PluginAutoUpdaterTests : IDisposable
{
    private const string Other = "ED.Assistant.Plugins.Other";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-autoupdate-");
    private readonly Shop _shop;
    private readonly App _app = new(new Version(1, 0, 46));
    private readonly PluginCatalog _catalog;

    public PluginAutoUpdaterTests()
    {
        _shop = new Shop(Directory.CreateDirectory(Path.Combine(_folder.FullName, "downloads")).FullName);
        _catalog = PluginCatalog.Create(Root);
    }

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task RunningPluginWithANewerVersion_IsStagedForTheNextStart()
    {
        var plugin = Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");

        var updated = await Updater().UpdateAsync();

        Assert.Equal(new[] { new PluginAutoUpdate(Key, "Sample", "1.1.0") }, updated);
        Assert.True(Directory.Exists(Path.Combine(Root, PluginInstaller.PendingFolder, Key)));
        Assert.True(plugin.IsUpdatePending);
        Assert.All(_shop.Downloaded, path => Assert.False(File.Exists(path))); // downloads are cleaned up
    }

    [Theory]
    [InlineData("1.1.0")]
    [InlineData("1.2.0")]
    public async Task SameOrNewerInstalled_IsNotDownloaded(string installed)
    {
        Installed(Key, installed, PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");

        Assert.Empty(await Updater().UpdateAsync());
        Assert.Empty(_shop.Downloaded);
    }

    [Fact]
    public async Task UpdateAlreadyStaged_IsNotDownloadedAgain()
    {
        var plugin = Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        plugin.PendingVersion = "1.1.0";
        _shop.Offer(Key, "1.1.0");

        Assert.Empty(await Updater().UpdateAsync());
        Assert.Empty(_shop.Downloaded);
    }

    [Fact]
    public async Task DisabledAndRemovedPlugins_AreLeftAlone()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Disabled);
        Installed(Other, "1.0.0", PluginLoadStatus.Loaded).IsRemovalPending = true;
        _shop.Offer(Key, "2.0.0");
        _shop.Offer(Other, "2.0.0");

        Assert.Empty(await Updater().UpdateAsync());
        Assert.Empty(_shop.Downloaded);
    }

    [Fact]
    public async Task PluginThatFailedToLoad_IsUpdated_TheNewVersionMayFixIt()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Failed);
        _shop.Offer(Key, "1.0.1");

        Assert.Single(await Updater().UpdateAsync());
    }

    [Fact]
    public async Task PluginsForAnotherSystem_AreIgnored()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "2.0.0", platforms: [PluginShopCatalog.CurrentPlatform == "linux" ? "windows" : "linux"]);

        Assert.Empty(await Updater().UpdateAsync());
    }

    [Fact]
    public async Task PluginsReleasedWithANewerApp_WaitForTheAppUpdate()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        _shop.AppVersion = "1.0.47";

        Assert.Empty(await Updater().UpdateAsync());
        Assert.Empty(_shop.Downloaded);
    }

    [Theory]
    [InlineData("1.0.46")]  // the running app's release
    [InlineData("1.0.40")]
    [InlineData(null)]      // catalog without an app version
    public async Task PluginsReleasedWithThisAppOrOlder_AreUpdated(string? appVersion)
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        _shop.AppVersion = appVersion;

        Assert.Single(await Updater().UpdateAsync());
    }

    [Fact]
    public async Task OneFailingDownload_DoesNotStopTheOthers()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        Installed(Other, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        _shop.Offer(Other, "1.1.0");
        _shop.FailFor = Key;

        var updated = await Updater().UpdateAsync();

        Assert.Equal(new[] { Other }, updated.Select(u => u.Key));
    }

    [Fact]
    public async Task UnreadableCatalog_UpdatesNothing_AndDoesNotThrow()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.CatalogFailure = new HttpRequestException("offline");

        Assert.Empty(await Updater().UpdateAsync());
    }

    [Fact]
    public async Task LocalBuild_WithoutACatalog_DoesNothing()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.IsConfigured = false;

        Assert.Empty(await Updater().UpdateAsync());
        Assert.Equal(0, _shop.CatalogRequests);
    }

    [Fact]
    public async Task Cancellation_IsNotSwallowed()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Updater().UpdateAsync(new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Describe_NamesEveryUpdatedPlugin()
    {
        Assert.Equal("Neural Text-to-Speech 1.1.0 is updated. Restart ED Assistant to use it.",
            PluginAutoUpdater.Describe([new("n", "Neural Text-to-Speech", "1.1.0")]));
        Assert.Equal("Explorer 1.3.0, Spansh 1.1.0 and Neural Text-to-Speech 1.1.0 are updated. Restart ED Assistant to use them.",
            PluginAutoUpdater.Describe([new("e", "Explorer", "1.3.0"), new("s", "Spansh", "1.1.0"), new("n", "Neural Text-to-Speech", "1.1.0")]));
    }

    [Fact]
    public void Setting_IsOnByDefault_AlsoForSettingsSavedBeforeIt()
    {
        Assert.True(new AppSettings().AutoUpdatePlugins);
        Assert.True(JsonSerializer.Deserialize<AppSettings>("""{ "AutoUpdate": true }""")!.AutoUpdatePlugins);
        Assert.False(JsonSerializer.Deserialize<AppSettings>("""{ "AutoUpdatePlugins": false }""")!.AutoUpdatePlugins);
    }

    // ───────────── Helpers ─────────────

    private PluginAutoUpdater Updater() => new(_catalog, _shop, new PluginInstaller(_catalog), _app);

    private InstalledPlugin Installed(string key, string version, PluginLoadStatus status)
    {
        var directory = CreateInstalledPlugin(Root, key: key);
        var plugin = new InstalledPlugin(new PluginDescriptor(key, directory, Path.Combine(directory, key + ".dll"),
            key == Key ? "Sample" : "Other", version, null))
        {
            Status = status
        };
        _catalog.AddOrReplace(plugin);
        return plugin;
    }

    private sealed class App(Version version) : IUpdateService
    {
        public Version CurrentVersion { get; } = version;
        public bool IsSupported => true;

        public Task<UpdateRelease?> FindNewerReleaseAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<UpdateRelease?>(null);

        public Task CheckAndInstallAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>The release catalog; downloads are real packages written on demand.</summary>
    private sealed class Shop(string downloads) : IPluginShop
    {
        private readonly List<PluginShopEntry> _entries = [];

        public bool IsConfigured { get; set; } = true;
        public string? AppVersion { get; set; } = "1.0.46";
        public Exception? CatalogFailure { get; set; }
        public string? FailFor { get; set; }
        public int CatalogRequests { get; private set; }
        public List<string> Downloaded { get; } = [];

        public void Offer(string key, string version, List<string>? platforms = null) => _entries.Add(new PluginShopEntry
        {
            Id = key, Name = key, Version = version, Platforms = platforms,
            Package = key + ".zip", Size = 1, Sha256 = new string('a', 64)
        });

        public Task<PluginShopCatalogResult> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            CatalogRequests++;
            return CatalogFailure is not null
                ? Task.FromException<PluginShopCatalogResult>(CatalogFailure)
                : Task.FromResult(new PluginShopCatalogResult(_entries, SignatureVerified: true, AppVersion));
        }

        public Task<string> DownloadAsync(PluginShopEntry entry, IProgress<double>? progress,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Id == FailFor)
                throw new InvalidDataException("hash mismatch");

            var path = CreatePackage(downloads, marker: entry.Version, key: entry.Id, fileName: $"{entry.Id}-{Guid.NewGuid():N}.zip");
            Downloaded.Add(path);
            return Task.FromResult(path);
        }
    }
}
