using ED.Assistant.Application.Updates;

namespace ED.Assistant.Tests.Updates;

/// <summary>
/// The Windows self-update hands over to Inno Setup: the setup must wait for the app to exit before it
/// replaces files and relaunches, or the new copy meets the old one shutting down and quits.
/// </summary>
public sealed class WindowsUpdateInstallerTests
{
    private static readonly string InstallerScript = File.ReadAllText(Path.Combine(FindRoot(), "installer", "ED.Assistant.iss"));

    [Fact]
    public void SilentUpgrade_PassesOurProcessIdToWaitFor()
    {
        var arguments = InnoSetupArguments.SilentUpgrade(4242, @"C:\Temp\ed-assistant-update\setup.log");

        Assert.Contains("/WAITPID=4242", arguments);
        Assert.Contains("/VERYSILENT", arguments);
        Assert.Contains("/SUPPRESSMSGBOXES", arguments);
        Assert.Contains("/CLOSEAPPLICATIONS", arguments);
        Assert.DoesNotContain("/RELAUNCH=0", arguments); // the updater wants the new version started
    }

    [Fact]
    public void SilentUpgrade_QuotesTheLogPath()
        => Assert.Contains("/LOG=\"C:\\Users\\Some One\\Temp\\setup.log\"",
            InnoSetupArguments.SilentUpgrade(1, @"C:\Users\Some One\Temp\setup.log"));

    [Fact]
    public void InstallerScript_WaitsForTheUpdatingProcessBeforeInstalling()
    {
        var initialize = InstallerScript[InstallerScript.IndexOf("function InitializeSetup", StringComparison.Ordinal)..];

        Assert.Contains("{param:WAITPID|0}", initialize);
        Assert.Contains("OpenProcess(SYNCHRONIZE", initialize);
        Assert.Contains("WaitForSingleObject(", initialize);
    }

    [Fact]
    public void InstallerScript_StillRelaunchesAfterASilentUpdate()
    {
        Assert.Contains("Check: ShouldRelaunch", InstallerScript);
        Assert.Contains("{param:RELAUNCH|1}", InstallerScript);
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
