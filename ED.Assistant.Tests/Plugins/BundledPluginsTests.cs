using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Plugins;

public sealed class BundledPluginsTests : IDisposable
{
    private const string Explorer = "ED.Assistant.Plugins.Explorer";
    private const string Market = "ED.Assistant.Plugins.MarketConnector";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-bundled-");

    // Next to the executable, and the user's plugins folder
    private string Source => Path.Combine(_folder.FullName, "app", BundledPlugins.FolderName);
    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void FirstStart_InstallsEveryBundledPlugin_EnabledLikeAnyInstalledPlugin()
    {
        Bundle(Explorer, "1.2.0");
        Bundle(Market, "0.1.0");

        var installed = Install();

        Assert.Equal(new[] { Explorer, Market }, installed);
        Assert.Equal(new[] { Explorer, Market }, PluginLoader.Discover(Root).Select(d => d.Key));
        Assert.True(File.Exists(Path.Combine(Root, Explorer, "runtimes", "native.bin"))); // sub-folders too
        Assert.Equal(new[] { Explorer, Market }, BundledPlugins.ReadInstalledList(Root).Order());
        AssertNoLeftovers();
    }

    [Fact]
    public void NextStart_ChangesNothing()
    {
        Bundle(Explorer, "1.2.0");
        Install();
        File.WriteAllText(Path.Combine(Root, Explorer, "user-file.txt"), "kept");

        Assert.Empty(Install());
        Assert.True(File.Exists(Path.Combine(Root, Explorer, "user-file.txt")));
    }

    [Fact]
    public void RemovedByTheUser_IsNotInstalledAgain()
    {
        Bundle(Explorer, "1.2.0");
        Install();
        Directory.Delete(Path.Combine(Root, Explorer), recursive: true);

        Assert.Empty(Install());
        Assert.False(Directory.Exists(Path.Combine(Root, Explorer)));
    }

    [Fact]
    public void BeingRemoved_IsLeftToTheUninstaller_AndNotInstalledAgainAfterwards()
    {
        Bundle(Explorer, "1.3.0");
        Installed(Explorer, "1.2.0");
        File.WriteAllText(Path.Combine(Root, Explorer, PluginLoader.REMOVAL_MARKER), "");

        Assert.Empty(Install());
        Assert.True(File.Exists(Path.Combine(Root, Explorer, PluginLoader.REMOVAL_MARKER)));

        Directory.Delete(Path.Combine(Root, Explorer), recursive: true); // the uninstaller's job
        Assert.Empty(Install());
    }

    [Fact]
    public void AppUpdateWithANewerPlugin_ReplacesTheInstalledOne_AndKeepsItsData()
    {
        Bundle(Explorer, "1.3.0");
        Installed(Explorer, "1.2.0");
        File.WriteAllText(Path.Combine(Root, Explorer, "obsolete.dll"), "old");
        var data = Directory.CreateDirectory(Path.Combine(Root, "_data", "explorer")).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), "{}");

        Assert.Equal(new[] { Explorer }, Install());

        Assert.Equal("1.3.0", Version(Path.Combine(Root, Explorer)));
        Assert.False(File.Exists(Path.Combine(Root, Explorer, "obsolete.dll")));
        Assert.True(File.Exists(Path.Combine(data, "settings.json")));
        AssertNoLeftovers();
    }

    [Theory]
    [InlineData("1.2.0")] // same
    [InlineData("1.4.0")] // updated from the catalog since
    public void InstalledSameOrNewer_IsKept(string installedVersion)
    {
        Bundle(Explorer, "1.2.0");
        Installed(Explorer, installedVersion);

        Assert.Empty(Install());
        Assert.Equal(installedVersion, Version(Path.Combine(Root, Explorer)));
        // Still remembered: removing it later must stick
        Assert.Contains(Explorer, BundledPlugins.ReadInstalledList(Root));
    }

    [Fact]
    public void UnreadableBundledVersion_NeverReplacesAnInstalledPlugin()
    {
        Bundle(Explorer, version: null);
        Installed(Explorer, "1.2.0");

        Assert.Empty(Install());
        Assert.Equal("1.2.0", Version(Path.Combine(Root, Explorer)));
    }

    [Fact]
    public void OtherInstalledPlugins_AreLeftAlone()
    {
        Bundle(Explorer, "1.2.0");
        Installed("ED.Assistant.Plugins.Spansh", "1.0.0");

        Install();

        Assert.Equal(new[] { Explorer, "ED.Assistant.Plugins.Spansh" }, PluginLoader.Discover(Root).Select(d => d.Key));
        Assert.DoesNotContain("ED.Assistant.Plugins.Spansh", BundledPlugins.ReadInstalledList(Root));
    }

    [Fact]
    public void FoldersThatAreNotPlugins_AreIgnored()
    {
        Directory.CreateDirectory(Path.Combine(Source, "_data"));
        Directory.CreateDirectory(Path.Combine(Source, "NoAssembly"));
        Bundle(Explorer, "1.2.0");

        Assert.Equal(new[] { Explorer }, Install());
        Assert.False(Directory.Exists(Path.Combine(Root, "NoAssembly")));
    }

    [Fact]
    public void NothingBundled_DoesNothing()
    {
        Assert.Empty(Install());
        Assert.False(Directory.Exists(Root));
    }

    [Fact]
    public void SourceIsThePluginsFolderItself_DoesNothing()
    {
        Installed(Explorer, "1.2.0");

        Assert.Empty(BundledPlugins.Install(Root, Root, ReadVersion));
        Assert.False(File.Exists(Path.Combine(Root, BundledPlugins.InstalledListFile)));
    }

    [Fact]
    public void Source_IsNextToTheExecutable_OrInTheMacBundlesResources()
    {
        var app = Path.Combine(_folder.FullName, "ED Assistant.app", "Contents", "MacOS");

        Assert.Equal(Path.Combine(app, "plugins"), BundledPlugins.SourceFor(app, macOS: false));
        Assert.Equal(Path.Combine(_folder.FullName, "ED Assistant.app", "Contents", "Resources", "plugins"),
            BundledPlugins.SourceFor(app + Path.DirectorySeparatorChar, macOS: true));
    }

    [Theory]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("v1.2.0-beta", "1.2.0")]
    [InlineData("1.2.0+abc", "1.2.0")]
    [InlineData("—", null)]
    [InlineData(null, null)]
    public void Versions_IgnoreSuffixes(string? value, string? expected)
        => Assert.Equal(expected is null ? null : System.Version.Parse(expected), PluginVersions.Parse(value));

    // ───────────── Helpers ─────────────

    private IReadOnlyList<string> Install() => BundledPlugins.Install(Source, Root, ReadVersion);

    // The real reader takes the assembly's version; these test plugins carry it in a file
    private static string? ReadVersion(string key, string directory) => Version(directory);

    private static string? Version(string directory)
    {
        var path = Path.Combine(directory, "version.txt");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private void Bundle(string key, string? version) => CreatePlugin(Path.Combine(Source, key), key, version);

    private void Installed(string key, string version) => CreatePlugin(Path.Combine(Root, key), key, version);

    private static void CreatePlugin(string directory, string key, string? version)
    {
        Directory.CreateDirectory(Path.Combine(directory, "runtimes"));
        File.WriteAllText(Path.Combine(directory, key + ".dll"), "not a real assembly");
        File.WriteAllText(Path.Combine(directory, "runtimes", "native.bin"), "native");
        if (version is not null)
            File.WriteAllText(Path.Combine(directory, "version.txt"), version);
    }

    private void AssertNoLeftovers()
        => Assert.False(Directory.Exists(Path.Combine(Root, PluginInstaller.StagingFolder)), "staging folder left behind");
}
