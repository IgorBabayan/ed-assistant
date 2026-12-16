using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ED.Assistant.Tests.Build;

/// <summary>
/// Guards the CI fixes for the release workflow: Node 24 actions, a clean AppImage (readable files,
/// valid AppStream metadata), Windows and Linux only, and plugin version raises made by CI on development.
/// </summary>
public sealed partial class ReleaseWorkflowTests
{
    private const string BundleId = "com.edassistant.app";

    private static readonly string Root = FindRoot();
    private static readonly string BuildWorkflow = Read(".github", "workflows", "build.yml");
    private static readonly string TestsWorkflow = Read(".github", "workflows", "tests.yml");

    // First major of each action that runs on Node 24 (older ones trigger the Node 20 deprecation warning)
    public static TheoryData<string, int> Node24Actions => new()
    {
        { "actions/checkout", 5 },
        { "actions/setup-dotnet", 5 },
        { "actions/upload-artifact", 6 },
        { "actions/download-artifact", 7 },
        { "actions/cache", 5 },
    };

    [Theory]
    [MemberData(nameof(Node24Actions))]
    public void Workflows_UseNode24Actions(string action, int minimumMajor)
    {
        var versions = ExternalActions()
            .Select(u => ActionUse().Match(u))
            .Where(m => m.Success && m.Groups["action"].Value == action)
            .ToList();

        Assert.NotEmpty(versions);
        Assert.All(versions, m => Assert.True(int.Parse(m.Groups["major"].Value) >= minimumMajor,
            $"{m.Value} still runs on Node 20; use v{minimumMajor} or later"));
    }

    [Fact]
    public void Workflows_PinEveryActionToAMajorVersion()
        => Assert.All(ExternalActions(), u => Assert.Matches(ActionUse(), u));

    private static IEnumerable<string> ExternalActions()
        => UsesLine().Matches(BuildWorkflow + "\n" + TestsWorkflow)
            .Select(m => m.Groups[1].Value)
            .Where(u => !u.StartsWith("./", StringComparison.Ordinal));

    [Fact]
    public void AppImage_MakesEveryFileReadableBeforePackaging()
    {
        var chmod = BuildWorkflow.IndexOf("chmod -R a+rX $APPDIR", StringComparison.Ordinal);
        var package = BuildWorkflow.IndexOf("./appimagetool-x86_64.AppImage --appimage-extract-and-run", StringComparison.Ordinal);

        Assert.True(chmod >= 0, "AppDir permissions are not normalized");
        Assert.True(package > chmod, "chmod must run before appimagetool");
    }

    [Fact]
    public void AppImage_ShipsAppStreamMetadata()
    {
        Assert.Contains("installer/linux/$BUNDLE_ID.appdata.xml $APPDIR/usr/share/metainfo/", BuildWorkflow);
        Assert.Contains("DESKTOP=$BUNDLE_ID.desktop", BuildWorkflow);
        Assert.Contains("cp $APPDIR/$DESKTOP $APPDIR/usr/share/applications/", BuildWorkflow);
        Assert.Contains($"BUNDLE_ID: {BundleId}", BuildWorkflow);
    }

    [Fact]
    public void AppStreamMetadata_MatchesTheDesktopEntry()
    {
        // appimagetool requires <desktop file>.appdata.xml, appstreamcli requires the file name to be the
        // component id and the id to be reverse-DNS; any mismatch fails the Linux build
        var path = Path.Combine(Root, "installer", "linux", BundleId + ".appdata.xml");
        var component = XDocument.Load(path).Root!;

        Assert.Equal("component", component.Name.LocalName);
        Assert.Equal("desktop-application", (string?)component.Attribute("type"));
        Assert.Equal(BundleId, (string?)component.Element("id"));
        Assert.Equal(BundleId + ".desktop", (string?)component.Element("launchable"));
        Assert.Equal("desktop-id", (string?)component.Element("launchable")?.Attribute("type"));
        Assert.Equal("ED.Assistant", (string?)component.Element("provides")?.Element("binary"));
        Assert.False(string.IsNullOrWhiteSpace((string?)component.Element("name")));
        Assert.False(string.IsNullOrWhiteSpace((string?)component.Element("summary")));
        Assert.NotNull(component.Element("description")?.Element("p"));
        Assert.NotNull(component.Element("metadata_license"));
    }

    /// <summary>macOS support was removed: neither the release, the app, the plugins nor the website may bring it back.</summary>
    [Fact]
    public void NothingTargetsMacOs()
    {
        var folders = new[] { "ED.Assistant", "ED.Assistant.Plugins.Abstractions", "Plugins", "installer", "docs", ".github" };
        var separator = Path.DirectorySeparatorChar;
        var files = folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Root, folder), "*", SearchOption.AllDirectories))
            .Append(Path.Combine(Root, "README.md"))
            .Where(file => Path.GetExtension(file) is ".cs" or ".axaml" or ".csproj" or ".yml" or ".sh" or ".py" or ".html" or ".md"
                           && !file.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
                           && !file.Contains($"{separator}bin{separator}", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(files);

        // "ExcludeAssets" lines keep the macOS native libraries of the voice packages out
        var mentions = files.SelectMany(file => File.ReadLines(file)
            .Where(line => MacOs().IsMatch(line) && !line.Contains("ExcludeAssets=\"all\"", StringComparison.Ordinal))
            .Select(line => $"{Path.GetRelativePath(Root, file)}: {line.Trim()}"));
        Assert.Empty(mentions);
    }

    [Fact]
    public void Tests_RaisePluginVersionsOnDevelopment_BeforeTheCheck()
    {
        var raise = TestsWorkflow.IndexOf("- name: Raise plugin versions", StringComparison.Ordinal);
        var check = TestsWorkflow.IndexOf("- name: Check plugin versions", StringComparison.Ordinal);
        var tests = TestsWorkflow.IndexOf("- name: Run tests", StringComparison.Ordinal);
        Assert.True(raise >= 0, "CI does not raise plugin versions");
        Assert.True(raise < check && check < tests, "the raise must come before the check, the check before the tests");

        var step = TestsWorkflow[raise..check];

        // Only a push to development is changed: pull requests and releases (workflow_call from master) still fail
        Assert.Contains("if: github.event_name == 'push' && github.ref == 'refs/heads/development'", step);
        Assert.Contains("bash installer/check-plugin-versions.sh --fix", step);
        Assert.Contains("-- 'Plugins/*/*.csproj'", step);
        Assert.Contains("git push -q origin HEAD:refs/heads/development", step);
        Assert.Contains("contents: write", TestsWorkflow);

        // The checkout has the tags the script compares with, and the check itself is unconditional
        Assert.Contains("fetch-depth: 0", TestsWorkflow);
        Assert.DoesNotContain("if:", TestsWorkflow[check..tests]);
    }

    [Fact]
    public void Release_WaitsForEveryPlatform()
        => Assert.Contains("needs: [test, version, linux, windows, plugins]", Job("release"));

    private static string Job(string name)
    {
        var start = BuildWorkflow.IndexOf($"\n  {name}:\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"job '{name}' not found");

        var next = NextJob().Match(BuildWorkflow, start + name.Length + 4);
        return next.Success ? BuildWorkflow[start..next.Index] : BuildWorkflow[start..];
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ED.Assistant", "ED.Assistant.csproj")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output folder");
    }

    [GeneratedRegex(@"^(?<action>[\w.-]+/[\w.-]+)@v(?<major>\d+)$", RegexOptions.Multiline)]
    private static partial Regex ActionUse();

    [GeneratedRegex(@"mac\s?os|\bosx\b|\.dmg\b|\bcodesign\b", RegexOptions.IgnoreCase)]
    private static partial Regex MacOs();

    [GeneratedRegex(@"uses:\s*(\S+)")]
    private static partial Regex UsesLine();

    [GeneratedRegex(@"\n  [\w-]+:\n")]
    private static partial Regex NextJob();
}
