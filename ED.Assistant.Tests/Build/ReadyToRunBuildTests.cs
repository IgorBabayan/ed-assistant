using System.Diagnostics;
using System.Xml.Linq;

namespace ED.Assistant.Tests.Build;

/// <summary>
/// Release packages are compiled ahead of time with ReadyToRun: the app starts from native code and keeps the
/// JIT. Native AOT is not an option while plugins are managed assemblies loaded at run time (it has no JIT and
/// can't load them), so it must not be switched on by accident either.
/// </summary>
public sealed class ReadyToRunBuildTests
{
    private const string Script = "installer/check-readytorun.py";

    private static readonly string Root = FindRoot();
    private static readonly string BuildWorkflow = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "build.yml"));
    private static readonly XDocument Host = XDocument.Load(Path.Combine(Root, "ED.Assistant", "ED.Assistant.csproj"));
    private static readonly string? Python = FindPython();

    [Fact]
    public void Host_PublishesReadyToRun_ForReleaseRuntimePublishesOnly()
    {
        var property = Assert.Single(Host.Descendants("PublishReadyToRun"));
        Assert.Equal("true", property.Value.Trim());

        // Debug builds and RID-less builds (the tests, `dotnet run`) stay plain IL: no crossgen, no implied runtime
        var condition = (string?)property.Parent!.Attribute("Condition") ?? "";
        Assert.Contains("'$(Configuration)' == 'Release'", condition);
        Assert.Contains("'$(RuntimeIdentifier)' != ''", condition);
    }

    [Theory]
    [InlineData("linux", "linux-x64")]
    [InlineData("windows", "win-x64")]
    public void EveryPlatformPublish_MeetsTheReadyToRunCondition(string job, string runtime)
    {
        var section = Job(job);

        Assert.Contains($"dotnet publish $PROJECT -c Release -r {runtime} --self-contained true", section);
        Assert.DoesNotContain("PublishReadyToRun=false", section);
    }

    /// <summary>The JIT has to stay: plugins are loaded from managed assemblies while the app runs.</summary>
    [Fact]
    public void NothingPublishesNativeAot_OrTrimsTheHost()
    {
        var projects = Directory.GetFiles(Path.Combine(Root, "Plugins"), "*.csproj", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "ED.Assistant", "ED.Assistant.csproj"))
            .Append(Path.Combine(Root, "ED.Assistant.Plugins.Abstractions", "ED.Assistant.Plugins.Abstractions.csproj"))
            .Select(XDocument.Load)
            .ToArray();
        Assert.True(projects.Length > 2);

        // Trimming removes host and framework code that only plugins call
        foreach (var property in new[] { "PublishAot", "PublishTrimmed" })
        {
            Assert.DoesNotContain(projects.SelectMany(p => p.Descendants(property)), e => e.Value.Trim() == "true");
            Assert.DoesNotContain($"{property}=true", BuildWorkflow, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void LinuxRelease_ChecksThePublishedAssemblies_BeforePackaging()
    {
        var section = Job("linux");
        var publish = section.IndexOf("dotnet publish $PROJECT", StringComparison.Ordinal);
        var check = section.IndexOf($"python3 {Script}", StringComparison.Ordinal);
        var package = section.IndexOf("- name: Build AppImage", StringComparison.Ordinal);

        Assert.True(check >= 0, "the release does not check that the app is ReadyToRun");
        Assert.True(publish < check && check < package, "the check runs after the publish and before the AppImage is built");

        // The app itself and the libraries most of the startup runs through
        foreach (var assembly in new[] { "ED.Assistant.dll", "Avalonia.Base.dll", "Avalonia.Controls.dll", "Microsoft.EntityFrameworkCore.dll" })
            Assert.Contains($"publish/linux-x64/{assembly}", section[check..package]);
    }

    // The real script on real files: the shared framework is ReadyToRun, this test assembly is plain IL
    [Fact]
    public void Check_PassesForAReadyToRunAssembly()
    {
        if (Python is null)
            return;

        var (exitCode, output) = Check(typeof(object).Assembly.Location);

        Assert.True(exitCode == 0, output);
        Assert.Contains("ReadyToRun: ", output);
    }

    [Fact]
    public void Check_FailsForAnIlOnlyAssembly_AndForFilesThatAreNoAssembly()
    {
        if (Python is null)
            return;

        var il = typeof(ReadyToRunBuildTests).Assembly.Location;
        var (ilExit, ilOutput) = Check(il);
        Assert.Equal(1, ilExit);
        Assert.Contains($"::error::{il} is not ReadyToRun", ilOutput);

        var text = Path.Combine(Root, "installer", "check-readytorun.py");
        Assert.Equal(1, Check(text).ExitCode);

        // One plain file fails the whole run, whatever comes with it
        Assert.Equal(1, Check(typeof(object).Assembly.Location, il).ExitCode);
    }

    [Fact]
    public void Check_WithoutFiles_PrintsItsUsage()
    {
        if (Python is null)
            return;

        Assert.Equal(2, Check().ExitCode);
    }

    private static (int ExitCode, string Output) Check(params string[] files)
    {
        var info = new ProcessStartInfo(Python!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.ArgumentList.Add(Path.Combine(Root, "installer", "check-readytorun.py"));
        foreach (var file in files)
            info.ArgumentList.Add(file);

        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }

    /// <summary>python3, or python where that is Python 3 (Windows); null when there is none to run the script with.</summary>
    private static string? FindPython()
    {
        foreach (var name in new[] { "python3", "python" })
        {
            try
            {
                var info = new ProcessStartInfo(name)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("import sys; sys.exit(0 if sys.version_info[0] == 3 else 1)");

                using var process = Process.Start(info)!;
                process.WaitForExit();
                if (process.ExitCode == 0)
                    return name;
            }
            catch (Exception)
            {
                // not installed
            }
        }

        return null;
    }

    private static string Job(string name)
    {
        var start = BuildWorkflow.IndexOf($"\n  {name}:\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"job '{name}' not found");

        var next = BuildWorkflow.IndexOf("\n  # ─", start + 1, StringComparison.Ordinal);
        return next >= 0 ? BuildWorkflow[start..next] : BuildWorkflow[start..];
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
