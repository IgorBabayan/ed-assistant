using System.Diagnostics;
using System.Xml.Linq;

namespace ED.Assistant.Tests.Build;

/// <summary>
/// A plugin changed since the last release gets a higher &lt;Version&gt; on its own: the pre-commit hook
/// raises it in the commit, the pre-push hook commits it for commits that skipped pre-commit (git am,
/// rebase, merge), and the build enables the hooks. Each scenario runs the real script and hooks in a
/// scratch repository; without bash and git (a bare Windows machine) the scenarios have nothing to run.
/// </summary>
public sealed class PluginVersionHooksTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly bool CanRun = Exists("bash", "--version") && Exists("git", "--version");

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-hooks-");
    private string Repo => Path.Combine(_folder.FullName, "repo");
    private string Csproj => Path.Combine(Repo, "Plugins", "P", "P.csproj");

    public void Dispose()
    {
        foreach (var file in _folder.EnumerateFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal;   // git's read-only pack files
        _folder.Delete(recursive: true);
    }

    [Fact]
    public void Hooks_RunTheScript_AndAreLfOnly()
    {
        var preCommit = File.ReadAllText(Path.Combine(Root, ".githooks", "pre-commit"));
        var prePush = File.ReadAllText(Path.Combine(Root, ".githooks", "pre-push"));

        Assert.Contains("installer/check-plugin-versions.sh --staged", preCommit);
        Assert.Contains("installer/check-plugin-versions.sh --fix", prePush);

        var attributes = File.ReadAllText(Path.Combine(Root, ".gitattributes"));
        Assert.Contains("*.sh text eol=lf", attributes);
        Assert.Contains(".githooks/* text eol=lf", attributes);
    }

    [Fact]
    public void Build_EnablesTheHooksOncePerClone_ButNotInCi()
    {
        var project = XDocument.Load(Path.Combine(Root, "ED.Assistant", "ED.Assistant.csproj"));
        var target = project.Descendants("Target").Single(t => (string?)t.Attribute("Name") == "EdEnableGitHooks");

        Assert.Equal("BeforeBuild", (string?)target.Attribute("BeforeTargets"));
        Assert.Contains("'$(CI)' != 'true'", (string?)target.Attribute("Condition"));
        Assert.Equal("$(EdGitHooksStamp)", (string?)target.Attribute("Outputs"));
        Assert.Contains("@(EdGitHook)", (string?)target.Attribute("Inputs"));   // again when a hook changes

        var commands = target.Elements("Exec").ToDictionary(e => (string)e.Attribute("Command")!,
            e => (string?)e.Attribute("Condition"));
        Assert.True(commands.ContainsKey("git config core.hooksPath .githooks"));

        // Git on Linux and macOS skips a hook without the executable bit, which a Windows commit can drop
        Assert.Equal("!$([MSBuild]::IsOSPlatform('Windows'))", commands["chmod +x .githooks/*"]);
    }

    [Fact]
    public void Check_FailsForAChangedPlugin_AndPassesOnceRaised()
    {
        if (!CanRun)
            return;
        Init();

        Change("a.cs");
        Git("commit", "-q", "--no-verify", "-am", "change");
        var (failed, output) = Script();
        Assert.NotEqual(0, failed);
        Assert.Contains("P changed since v1.0.0 but its version is still 1.5.0", output);

        SetVersion("1.6.0");
        Git("commit", "-q", "--no-verify", "-am", "raise");
        (failed, output) = Script();
        Assert.Equal(0, failed);
        Assert.Contains("P: 1.5.0 -> 1.6.0", output);
    }

    [Fact]
    public void PreCommit_RaisesThePatchVersionInTheSameCommit_Once()
    {
        if (!CanRun)
            return;
        Init();

        Change("a.cs");
        Git("commit", "-q", "-am", "change");
        Assert.Equal("1.5.1", CommittedVersion("HEAD"));
        Assert.Equal("", Git("status", "--porcelain"));

        // Above the released version: later changes keep it
        Change("b.cs");
        Git("add", "-A");
        Git("commit", "-q", "-m", "second change");
        Assert.Equal("1.5.1", CommittedVersion("HEAD"));
    }

    [Fact]
    public void PreCommit_KeepsLineEndings_AndLeavesOtherCsprojEditsUnstaged()
    {
        if (!CanRun)
            return;
        Init(crlf: true);

        Change("a.cs");
        File.AppendAllText(Csproj, "<!-- not staged -->\r\n");
        Git("add", "Plugins/P/a.cs");
        Git("commit", "-q", "-m", "change");

        var committed = Git("show", "HEAD:Plugins/P/P.csproj");
        Assert.Contains("<Version>1.5.1</Version>\r\n", committed);
        Assert.DoesNotContain("not staged", committed);
        Assert.Contains("<Version>1.5.1</Version>\r\n", File.ReadAllText(Csproj));
        Assert.Contains("not staged", File.ReadAllText(Csproj));
    }

    [Fact]
    public void PreCommit_LeavesAnUnchangedPlugin_AndAHandRaisedVersionAlone()
    {
        if (!CanRun)
            return;
        Init();

        File.WriteAllText(Path.Combine(Repo, "other.txt"), "x");
        Git("add", "-A");
        Git("commit", "-q", "-m", "not a plugin");
        Assert.Equal("1.5.0", CommittedVersion("HEAD"));

        Change("a.cs");
        SetVersion("2.0.0");
        Git("commit", "-q", "-am", "raised by hand");
        Assert.Equal("2.0.0", CommittedVersion("HEAD"));
    }

    [Fact]
    public void PrePush_CommitsTheRaiseForCommitsThatSkippedPreCommit_AndStopsThePush()
    {
        if (!CanRun)
            return;
        Init();
        var remote = Path.Combine(_folder.FullName, "remote.git");
        Run("git", _folder.FullName, "init", "-q", "--bare", remote);
        Git("remote", "add", "origin", remote);
        Git("push", "-q", "origin", "HEAD:refs/heads/main");

        Change("a.cs");
        Git("commit", "-q", "--no-verify", "-am", "applied by git am");

        var (exit, output) = Run("git", Repo, "push", "-q", "origin", "HEAD:refs/heads/main");
        Assert.NotEqual(0, exit);
        Assert.Contains("push again", output);
        Assert.Equal("1.5.1", CommittedVersion("HEAD"));
        Assert.StartsWith("chore(plugins): raise the versions", Git("log", "-1", "--format=%s"));

        (exit, _) = Run("git", Repo, "push", "-q", "origin", "HEAD:refs/heads/main");
        Assert.Equal(0, exit);
        Assert.Contains("<Version>1.5.1</Version>", Run("git", _folder.FullName, "--git-dir", remote, "show",
            "main:Plugins/P/P.csproj").Output);
    }

    // A released plugin P (1.5.0, tag v1.0.0) with the repository's script and hooks
    private void Init(bool crlf = false)
    {
        Directory.CreateDirectory(Path.Combine(Repo, "Plugins", "P"));
        Directory.CreateDirectory(Path.Combine(Repo, "installer"));
        File.Copy(Path.Combine(Root, "installer", "check-plugin-versions.sh"),
            Path.Combine(Repo, "installer", "check-plugin-versions.sh"));

        var nl = crlf ? "\r\n" : "\n";
        File.WriteAllText(Csproj, string.Join(nl, "<Project>", "  <PropertyGroup>", "    <Version>1.5.0</Version>",
            "  </PropertyGroup>", "</Project>", ""));
        File.WriteAllText(Path.Combine(Repo, "Plugins", "P", "a.cs"), "a\n");

        Git("init", "-q");
        Git("config", "user.email", "test@example.com");
        Git("config", "user.name", "test");
        Git("config", "core.autocrlf", "false");
        Git("add", "-A");
        Git("commit", "-q", "-m", "release");
        Git("tag", "v1.0.0");
        Git("config", "core.hooksPath", Hooks().Replace('\\', '/'));
    }

    // The repository's hooks, executable as the build makes them: git may have them without the bit
    private string Hooks()
    {
        var hooks = Directory.CreateDirectory(Path.Combine(_folder.FullName, "hooks")).FullName;
        foreach (var hook in Directory.GetFiles(Path.Combine(Root, ".githooks")))
        {
            var copy = Path.Combine(hooks, Path.GetFileName(hook));
            File.Copy(hook, copy);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(copy, File.GetUnixFileMode(copy) | UnixFileMode.UserExecute |
                    UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }

        return hooks;
    }

    private void Change(string file) => File.AppendAllText(Path.Combine(Repo, "Plugins", "P", file), "changed\n");

    private void SetVersion(string version)
    {
        var text = File.ReadAllText(Csproj);
        var start = text.IndexOf("<Version>", StringComparison.Ordinal) + "<Version>".Length;
        var end = text.IndexOf("</Version>", start, StringComparison.Ordinal);
        File.WriteAllText(Csproj, text[..start] + version + text[end..]);
    }

    private string CommittedVersion(string rev)
    {
        var text = Git("show", $"{rev}:Plugins/P/P.csproj");
        var start = text.IndexOf("<Version>", StringComparison.Ordinal) + "<Version>".Length;
        return text[start..text.IndexOf("</Version>", start, StringComparison.Ordinal)];
    }

    private (int Exit, string Output) Script() => Run("bash", Repo, "installer/check-plugin-versions.sh");

    private string Git(params string[] args)
    {
        var (exit, output) = Run("git", Repo, args);
        Assert.True(exit == 0, $"git {string.Join(' ', args)} failed: {output}");
        return output;
    }

    private static (int Exit, string Output) Run(string file, string directory, params string[] args)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        // A developer's global hooks path or identity must not leak into the scratch repositories
        info.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";

        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, stdout.Result + stderr.Result);
    }

    private static bool Exists(string file, string arg)
    {
        try
        {
            return Run(file, Path.GetTempPath(), arg).Exit == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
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
