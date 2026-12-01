using System.Xml.Linq;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Tests.Updates;

/// <summary>
/// Release builds show the release version (v1.0.30), not the project's default (v1.0.0):
/// CI passes -p:AppVersion and the project turns it into the assembly version the app reads.
/// </summary>
public sealed class AppVersionTests
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void Project_MapsAppVersionToTheAssemblyVersion()
    {
        var project = XDocument.Load(Path.Combine(Root, "ED.Assistant", "ED.Assistant.csproj")).Root!;

        var group = Assert.Single(project.Elements("PropertyGroup"),
            g => ((string?)g.Attribute("Condition"))?.Contains("$(AppVersion)", StringComparison.Ordinal) == true);

        Assert.Equal("$(AppVersion)", (string?)group.Element("Version"));
        Assert.Equal("$(AppVersion).0", (string?)group.Element("AssemblyVersion"));
        Assert.Equal("$(AppVersion).0", (string?)group.Element("FileVersion"));
    }

    [Fact]
    public void Workflow_PassesTheReleaseVersion()
    {
        var workflow = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "build.yml"));

        Assert.Contains("-p:AppVersion=$VERSION", workflow);
    }

    [Theory]
    [InlineData(1, 0, 30, 0, "ED Assistant v1.0.30")]
    [InlineData(1, 0, 0, 0, "ED Assistant v1.0.0")]
    public void FormatVersion(int major, int minor, int build, int revision, string text)
        => Assert.Equal(text, MainWindowViewModel.FormatVersion(new Version(major, minor, build, revision)));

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
