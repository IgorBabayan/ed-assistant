using System.Text.Json;
using ED.Assistant.Application.Updates;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

/// <summary>New plugin versions are announced, never installed: they are updated with the "Update" button.</summary>
public sealed class PluginUpdateCheckerTests : IDisposable
{
    private const string Other = "ED.Assistant.Plugins.Other";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-updatecheck-");
    private readonly Shop _shop = new();
    private readonly App _app = new(new Version(1, 0, 46));
    private readonly PluginCatalog _catalog;

    public PluginUpdateCheckerTests() => _catalog = PluginCatalog.Create(Root);

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task NewerVersion_IsAnnounced_NothingIsInstalled()
    {
        var plugin = Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        var checker = Checker();

        var updates = await checker.CheckAsync();

        Assert.Equal(new[] { new PluginUpdate(Key, "Sample", "1.1.0") }, updates);
        Assert.False(plugin.IsUpdatePending);
        Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.PendingFolder)));
        Assert.NotNull(checker.Latest);
    }

    [Fact]
    public async Task EachVersion_IsAnnouncedOncePerRun_ANewerOneAgain()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        var checker = Checker();

        Assert.Single(await checker.CheckAsync());
        Assert.Empty(await checker.CheckAsync());

        _shop.Clear();
        _shop.Offer(Key, "1.2.0");
        Assert.Equal("1.2.0", Assert.Single(await checker.CheckAsync()).Version);
        Assert.Equal(3, _shop.CatalogRequests);
    }

    [Theory]
    [InlineData("1.1.0")]
    [InlineData("1.2.0")]
    public async Task SameOrNewerInstalled_IsNotAnnounced(string installed)
    {
        Installed(Key, installed, PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");

        Assert.Empty(await Checker().CheckAsync());
    }

    [Fact]
    public async Task UpdateInstalledAndWaitingForTheRestart_IsNotAnnounced()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded).PendingVersion = "1.1.0";
        _shop.Offer(Key, "1.1.0");

        Assert.Empty(await Checker().CheckAsync());
    }

    [Fact]
    public async Task DisabledAndRemovedPlugins_AreNotAnnounced()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Disabled);
        Installed(Other, "1.0.0", PluginLoadStatus.Loaded).IsRemovalPending = true;
        _shop.Offer(Key, "2.0.0");
        _shop.Offer(Other, "2.0.0");

        Assert.Empty(await Checker().CheckAsync());
    }

    [Fact]
    public async Task PluginThatFailedToLoad_IsAnnounced_TheNewVersionMayFixIt()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Failed);
        _shop.Offer(Key, "1.0.1");

        Assert.Single(await Checker().CheckAsync());
    }

    [Fact]
    public async Task PluginsForAnotherSystem_AreIgnored()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "2.0.0", platforms: [PluginShopCatalog.CurrentPlatform == "linux" ? "windows" : "linux"]);

        Assert.Empty(await Checker().CheckAsync());
    }

    [Fact]
    public async Task PluginsReleasedWithANewerApp_WaitForTheAppUpdate()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        _shop.AppVersion = "1.0.47";

        Assert.Empty(await Checker().CheckAsync());
    }

    [Theory]
    [InlineData("1.0.46")]  // the running app's release
    [InlineData("1.0.40")]
    [InlineData(null)]      // catalog without an app version
    public async Task PluginsReleasedWithThisAppOrOlder_AreAnnounced(string? appVersion)
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.Offer(Key, "1.1.0");
        _shop.AppVersion = appVersion;

        Assert.Single(await Checker().CheckAsync());
    }

    [Fact]
    public async Task UnreadableCatalog_AnnouncesNothing_AndDoesNotThrow()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.CatalogFailure = new HttpRequestException("offline");
        var checker = Checker();

        Assert.Empty(await checker.CheckAsync());
        Assert.Null(checker.Latest);
    }

    [Fact]
    public async Task LocalBuild_WithoutACatalog_DoesNothing()
    {
        Installed(Key, "1.0.0", PluginLoadStatus.Loaded);
        _shop.IsConfigured = false;

        Assert.Empty(await Checker().CheckAsync());
        Assert.Equal(0, _shop.CatalogRequests);
    }

    [Fact]
    public async Task Cancellation_IsNotSwallowed()
    {
        _shop.CatalogFailure = new OperationCanceledException();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Checker().CheckAsync());
    }

    [Fact]
    public void Describe_NamesEveryPlugin_AndWhereToUpdate()
    {
        Assert.Equal("Spansh v1.1.0 is available. Update it in Settings → Plugins.",
            PluginUpdateChecker.Describe([new("s", "Spansh", "1.1.0")]));
        Assert.Equal("Explorer v1.5.0, Spansh v1.1.0 and Neural Text-to-Speech v1.3.0 are available. Update them in Settings → Plugins.",
            PluginUpdateChecker.Describe([new("e", "Explorer", "1.5.0"), new("s", "Spansh", "1.1.0"), new("n", "Neural Text-to-Speech", "1.3.0")]));
    }

    [Fact]
    public void AutoUpdateSetting_IsGone_OldSettingsStillLoad()
    {
        Assert.DoesNotContain("AutoUpdatePlugins", JsonSerializer.Serialize(new AppSettings()));
        Assert.True(JsonSerializer.Deserialize<AppSettings>("""{ "AutoUpdate": true, "AutoUpdatePlugins": true }""")!.AutoUpdate);
    }

    // ───────────── Helpers ─────────────

    private PluginUpdateChecker Checker() => new(_catalog, _shop, _app);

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

        public Task<bool> InstallAsync(UpdateRelease release, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    /// <summary>The release catalog; downloading from it fails the test.</summary>
    private sealed class Shop : IPluginShop
    {
        private readonly List<PluginShopEntry> _entries = [];

        public bool IsConfigured { get; set; } = true;
        public string? AppVersion { get; set; } = "1.0.46";
        public Exception? CatalogFailure { get; set; }
        public int CatalogRequests { get; private set; }

        public void Offer(string key, string version, List<string>? platforms = null) => _entries.Add(new PluginShopEntry
        {
            Id = key, Name = key, Version = version, Platforms = platforms,
            Package = key + ".zip", Size = 1, Sha256 = new string('a', 64)
        });

        public void Clear() => _entries.Clear();

        public Task<PluginShopCatalogResult> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            CatalogRequests++;
            return CatalogFailure is not null
                ? Task.FromException<PluginShopCatalogResult>(CatalogFailure)
                : Task.FromResult(new PluginShopCatalogResult(_entries.ToList(), SignatureVerified: true, AppVersion));
        }

        public Task<string> DownloadAsync(PluginShopEntry entry, IProgress<double>? progress,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The update check must never download a plugin.");
    }
}
