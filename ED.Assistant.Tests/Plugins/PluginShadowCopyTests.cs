using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

/// <summary>Plugins run from a copy, so their installed folder can be updated or deleted while they run.</summary>
public sealed class PluginShadowCopyTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-shadow-");

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Prepare_CopiesThePluginFolder_OutsideTheInstalledOne()
    {
        var installed = CreateInstalledPlugin(Root, marker: "v1");
        Directory.CreateDirectory(Path.Combine(installed, "runtimes", "native"));
        File.WriteAllText(Path.Combine(installed, "runtimes", "native", "lib.so"), "native");

        var copy = PluginShadowCopy.Prepare(Root, Describe());

        Assert.StartsWith(Path.Combine(Root, PluginShadowCopy.FolderName, Key), copy);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(copy, "marker.txt")));
        Assert.True(File.Exists(Path.Combine(copy, Key + ".dll")));
        Assert.Equal("native", File.ReadAllText(Path.Combine(copy, "runtimes", "native", "lib.so")));
        // The copy is never discovered as a plugin of its own
        Assert.Equal(Key, Assert.Single(PluginLoader.Discover(Root)).Key);
    }

    [Fact]
    public void Prepare_SameBuild_ReusesItsCopy()
    {
        CreateInstalledPlugin(Root);
        var first = PluginShadowCopy.Prepare(Root, Describe());
        // A copy that was used is not made again: startup costs a directory listing
        File.WriteAllText(Path.Combine(first, "used.txt"), "yes");

        var second = PluginShadowCopy.Prepare(Root, Describe());

        Assert.Equal(first, second);
        Assert.True(File.Exists(Path.Combine(second, "used.txt")));
    }

    [Fact]
    public void Prepare_AfterAnUpdate_CopiesTheNewBuild()
    {
        var installed = CreateInstalledPlugin(Root, marker: "v1");
        var first = PluginShadowCopy.Prepare(Root, Describe());

        File.WriteAllText(Path.Combine(installed, "marker.txt"), "version 2");
        var second = PluginShadowCopy.Prepare(Root, Describe());

        Assert.NotEqual(first, second);
        Assert.Equal("version 2", File.ReadAllText(Path.Combine(second, "marker.txt")));
        // The old copy may still be loaded: it is left for the next start
        Assert.Equal("v1", File.ReadAllText(Path.Combine(first, "marker.txt")));
    }

    [Fact]
    public void Prepare_AnInterruptedCopy_IsMadeAgain()
    {
        CreateInstalledPlugin(Root, marker: "v1");
        var copy = PluginShadowCopy.Prepare(Root, Describe());
        File.Delete(Path.Combine(copy, PluginShadowCopy.ReadyMarker));
        File.Delete(Path.Combine(copy, "marker.txt"));

        var again = PluginShadowCopy.Prepare(Root, Describe());

        Assert.Equal(copy, again);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(again, "marker.txt")));
    }

    [Fact]
    public void Cleanup_DeletesEveryCopyButTheOnesInUse()
    {
        var installed = CreateInstalledPlugin(Root, marker: "v1");
        var old = PluginShadowCopy.Prepare(Root, Describe());
        File.WriteAllText(Path.Combine(installed, "marker.txt"), "version 2");
        var current = PluginShadowCopy.Prepare(Root, Describe());
        CreateInstalledPlugin(Root, key: "ED.Assistant.Plugins.Removed");
        var removed = PluginShadowCopy.Prepare(Root, Describe("ED.Assistant.Plugins.Removed"));

        PluginShadowCopy.Cleanup(Root, [current]);

        Assert.True(Directory.Exists(current));
        Assert.False(Directory.Exists(old));
        Assert.False(Directory.Exists(removed));
        Assert.False(Directory.Exists(Path.GetDirectoryName(removed)));
    }

    [Fact]
    public void Cleanup_WithNothingInUse_RemovesTheRuntimeFolder()
    {
        CreateInstalledPlugin(Root);
        PluginShadowCopy.Prepare(Root, Describe());

        PluginShadowCopy.Cleanup(Root, []);

        Assert.False(Directory.Exists(Path.Combine(Root, PluginShadowCopy.FolderName)));
        // The installed plugin is untouched
        Assert.True(File.Exists(Path.Combine(Root, Key, "marker.txt")));
    }

    [Fact]
    public void Fingerprint_IgnoresTheHostsMarkers()
    {
        var installed = CreateInstalledPlugin(Root);
        var before = PluginShadowCopy.Fingerprint(installed);

        File.WriteAllText(Path.Combine(installed, PluginLoader.REMOVAL_MARKER), string.Empty);

        Assert.Equal(before, PluginShadowCopy.Fingerprint(installed));
    }

    private PluginDescriptor Describe(string key = Key)
    {
        var directory = Path.Combine(Root, key);
        return new PluginDescriptor(key, directory, Path.Combine(directory, key + ".dll"), key, "1.0.0", null);
    }
}
