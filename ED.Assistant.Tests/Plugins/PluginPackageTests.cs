using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

public sealed class PluginPackageTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-package-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void ReadKey_ValidPackage_ReturnsThePluginFolderName()
    {
        var package = CreatePackage(_folder.FullName);

        Assert.Equal(Key, PluginPackage.ReadKey(package));
    }

    [Fact]
    public void ReadKey_PackageWithoutDirectoryEntries_IsAccepted()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}/{Key}.dll"] = "dll"
        });

        Assert.Equal(Key, PluginPackage.ReadKey(package));
    }

    [Fact]
    public void ReadKey_FilesAtTheRoot_AreRejected()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}.dll"] = "dll"
        });

        Assert.Throws<InvalidDataException>(() => PluginPackage.ReadKey(package));
    }

    [Fact]
    public void ReadKey_TwoFolders_AreRejected()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}/{Key}.dll"] = "dll",
            ["Other/Other.dll"] = "dll"
        });

        Assert.Throws<InvalidDataException>(() => PluginPackage.ReadKey(package));
    }

    [Fact]
    public void ReadKey_WithoutTheMainAssembly_IsRejected()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}/Something.dll"] = "dll"
        });

        var error = Assert.Throws<InvalidDataException>(() => PluginPackage.ReadKey(package));
        Assert.Contains($"{Key}/{Key}.dll", error.Message);
    }

    [Fact]
    public void ReadKey_EmptyPackage_IsRejected()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>());

        Assert.Throws<InvalidDataException>(() => PluginPackage.ReadKey(package));
    }

    [Fact]
    public void ReadKey_NotAZip_IsRejected()
    {
        var path = Path.Combine(_folder.FullName, "plugin.zip");
        File.WriteAllText(path, "definitely not a zip");

        Assert.Throws<InvalidDataException>(() => PluginPackage.ReadKey(path));
    }

    [Fact]
    public void Extract_WritesTheFolderContentsWithoutTheFolder()
    {
        var package = CreatePackage(_folder.FullName, marker: "hello");
        var destination = Path.Combine(_folder.FullName, "out");

        var key = PluginPackage.Extract(package, destination);

        Assert.Equal(Key, key);
        Assert.True(File.Exists(Path.Combine(destination, Key + ".dll")));
        Assert.Equal("hello", File.ReadAllText(Path.Combine(destination, "marker.txt")));
        Assert.False(Directory.Exists(Path.Combine(destination, Key)));
    }

    [Fact]
    public void Extract_KeepsSubfolders()
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}/{Key}.dll"] = "dll",
            [$"{Key}/runtimes/linux-x64/native/lib.so"] = "native"
        });
        var destination = Path.Combine(_folder.FullName, "out");

        PluginPackage.Extract(package, destination);

        Assert.Equal("native", File.ReadAllText(Path.Combine(destination, "runtimes", "linux-x64", "native", "lib.so")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("sub/../../evil.txt")]
    [InlineData("./evil.txt")]
    public void Extract_PathTraversal_IsRejected(string relative)
    {
        var package = CreateZip(_folder.FullName, new Dictionary<string, string?>
        {
            [$"{Key}/{Key}.dll"] = "dll",
            [$"{Key}/{relative}"] = "evil"
        });
        var destination = Path.Combine(_folder.FullName, "out");

        Assert.Throws<InvalidDataException>(() => PluginPackage.Extract(package, destination));
        Assert.False(File.Exists(Path.Combine(_folder.FullName, "evil.txt")));
    }

    [Fact]
    public void Extract_HonoursCancellation()
    {
        var package = CreatePackage(_folder.FullName);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            PluginPackage.Extract(package, Path.Combine(_folder.FullName, "out"), cancelled.Token));
    }

    [Theory]
    [InlineData("ED.Assistant.Plugins.Explorer", true)]
    [InlineData("My-Plugin_2", true)]
    [InlineData("a", false)]
    [InlineData("_data", false)]
    [InlineData("1plugin", false)]
    [InlineData("bad name", false)]
    [InlineData("bad/name", false)]
    [InlineData("..", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidKey(string? key, bool expected) => Assert.Equal(expected, PluginPackage.IsValidKey(key));
}
