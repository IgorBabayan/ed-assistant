using System.Xml.Linq;

namespace ED.Assistant.Tests.Build;

/// <summary>
/// Only Explorer and Market Connector ship with the app; every other plugin is download-only,
/// in release packages and in Debug builds alike.
/// </summary>
public sealed class BundledPluginsBuildTests
{
    private static readonly string[] Bundled = ["ED.Assistant.Plugins.Explorer", "ED.Assistant.Plugins.MarketConnector"];

    private static readonly string Root = FindRoot();
    private static readonly string BuildWorkflow = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "build.yml"));

    private static IReadOnlyList<string> ProjectNames()
        => [.. Directory.GetFiles(Path.Combine(Root, "Plugins"), "*.csproj", SearchOption.AllDirectories)
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .Order(StringComparer.Ordinal)];

    public static TheoryData<string> PluginProjects()
    {
        var data = new TheoryData<string>();
        foreach (var name in ProjectNames())
            data.Add(name);
        return data;
    }

    [Fact]
    public void OnlyExplorerAndMarketConnector_AreBundled()
    {
        var bundled = ProjectNames()
            .Where(name => Property(name, "EdPluginBundled") == "true")
            .Order(StringComparer.Ordinal);

        Assert.Equal(Bundled, bundled);
    }

    [Theory]
    [MemberData(nameof(PluginProjects))]
    public void DebugBuilds_DeployOnlyBundledPlugins_ByDefault(string name)
    {
        var condition = DeployTarget(name)?.Attribute("Condition")?.Value ?? "";

        Assert.Contains("'$(Configuration)' == 'Debug'", condition);
        if (Bundled.Contains(name))
            Assert.DoesNotContain("EdDeployPlugin", condition);
        else
            Assert.Contains("'$(EdDeployPlugin)' == 'true'", condition);
    }

    [Theory]
    [InlineData("linux", "bash installer/bundle-plugins.sh publish/linux-x64/plugins")]
    [InlineData("windows", "bash installer/bundle-plugins.sh publish/win-x64/plugins")]
    [InlineData("macos", "cp -R build/bundled-plugins \"$APP/Contents/Resources/plugins\"")]
    public void EveryPlatformPackage_ShipsTheBundledPlugins(string job, string command)
    {
        var section = Job(job);

        Assert.Contains(command, section);
        // Bundled after the app is published and before it is packaged
        Assert.True(section.IndexOf("dotnet publish $PROJECT", StringComparison.Ordinal)
                    < section.IndexOf("bundle-plugins.sh", StringComparison.Ordinal));
    }

    [Fact]
    public void MacOs_KeepsPluginsOutOfContentsMacOS_AndCopiesThemBeforeSigning()
    {
        var job = Job("macos");

        // codesign --deep rejects dotted folders (ED.Assistant.Plugins.Explorer) in Contents/MacOS
        Assert.DoesNotContain("publish/$RID/plugins", job);
        Assert.DoesNotContain("Contents/MacOS/plugins", job);
        Assert.True(job.IndexOf("Contents/Resources/plugins", StringComparison.Ordinal)
                    < job.IndexOf("codesign --force", StringComparison.Ordinal), "plugins must be in the bundle before it is signed");
    }

    // Settings → Plugins offers an update only when the catalog's version is higher than the installed one:
    // a plugin changed without raising <Version> never reaches existing installs
    [Theory]
    [MemberData(nameof(PluginProjects))]
    public void EveryPlugin_DeclaresAVersionTheUpdateCheckCanCompare(string name)
        => Assert.NotNull(ED.Assistant.Plugins.PluginVersions.Parse(Property(name, "Version")));

    [Fact]
    public void NeuralTextToSpeech_IsPastItsFirstRelease()
        => Assert.True(ED.Assistant.Plugins.PluginVersions.Parse(Property("ED.Assistant.Plugins.NeuralTextToSpeech", "Version"))
                       > new Version(1, 0, 0), "1.0.0 shipped without the settings fixes: installs must see an update");

    [Fact]
    public void NeuralTextToSpeech_ShipsTheSpokenTextRewrite_AsAnUpdate()
        => Assert.True(ED.Assistant.Plugins.PluginVersions.Parse(Property("ED.Assistant.Plugins.NeuralTextToSpeech", "Version"))
                       >= new Version(1, 2, 0),
            "1.1.0 passed system names and numbers to the voice unchanged (only 'P' of 'ZF-P b19-2' was said): installs must see an update");

    [Fact]
    public void Explorer_ShipsTheValuablePlanetsGroup_AsAnUpdate()
        => Assert.True(ED.Assistant.Plugins.PluginVersions.Parse(Property("ED.Assistant.Plugins.Explorer", "Version"))
                       >= new Version(1, 4, 0),
            "1.3.0 had no Valuable Planets group (nor its IsValuable column): installs must see an update");

    [Fact]
    public void BundleScript_SelectsPluginsByTheirProjectProperty()
    {
        var script = File.ReadAllText(Path.Combine(Root, "installer", "bundle-plugins.sh"));

        Assert.Contains("-getProperty:EdPluginBundled", script);
        Assert.Contains("Plugins/*/*.csproj", script);
        Assert.Contains("$dest/$name/$name.dll", script);
    }

    private static string? Property(string name, string property)
        => Project(name).Descendants(property).Select(e => e.Value.Trim()).LastOrDefault();

    private static XElement? DeployTarget(string name)
        => Project(name).Elements("Target").FirstOrDefault(t => (string?)t.Attribute("Name") == "DeployPluginLocally");

    private static XElement Project(string name)
        => XDocument.Load(Path.Combine(Root, "Plugins", name, name + ".csproj")).Root!;

    private static string Job(string name)
    {
        var start = BuildWorkflow.IndexOf($"\n  {name}:\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"job '{name}' not found");

        var next = BuildWorkflow.IndexOf("\n  # ───", start + 1, StringComparison.Ordinal);
        return next > 0 ? BuildWorkflow[start..next] : BuildWorkflow[start..];
    }

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ED.Assistant", "ED.Assistant.csproj")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output folder");
    }
}
