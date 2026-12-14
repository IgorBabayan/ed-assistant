using ED.Assistant.Application.Diagnostics;

namespace ED.Assistant.Tests.Diagnostics;

/// <summary>crash.log: what closed the app is written next to the settings, newest entries kept.</summary>
public sealed class CrashLogTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-crash-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Write_AppendsTheSourceTimeAndStackTrace()
    {
        var log = new CrashLog(_folder.FullName);
        var time = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        log.Write("UI thread exception", Thrown(new InvalidOperationException("first")), time);
        log.Write("Unhandled exception", Thrown(new IOException("second")), time);

        var text = File.ReadAllText(Path.Combine(_folder.FullName, CrashLog.FileName));
        Assert.StartsWith("[2026-12-14T12:00:00.0000000+00:00] UI thread exception", text);
        Assert.Contains("System.InvalidOperationException: first", text);
        Assert.Contains(nameof(Thrown), text); // the stack trace, not just the message
        Assert.Contains("] Unhandled exception", text);
        Assert.Contains("System.IO.IOException: second", text);
    }

    [Fact]
    public void Write_CreatesTheFolder()
    {
        var folder = Path.Combine(_folder.FullName, "config");

        new CrashLog(folder).Write("Unhandled exception", new Exception("boom"));

        Assert.True(File.Exists(Path.Combine(folder, CrashLog.FileName)));
    }

    [Fact]
    public void Write_FileGrownPastTheLimit_KeepsTheNewestEntries()
    {
        var log = new CrashLog(_folder.FullName);
        var big = new string('x', 4096);
        for (var i = 0; CurrentLength(log) <= CrashLog.MaxBytes; i++)
            log.Write($"old {i}", new Exception(big));

        log.Write("newest", new Exception("last"));

        var text = File.ReadAllText(log.Path);
        Assert.True(text.Length < CrashLog.MaxBytes);
        Assert.StartsWith("[", text); // cut at an entry, not inside one
        Assert.DoesNotContain("] old 0 ", text);
        Assert.Contains("] newest ", text);
    }

    [Fact]
    public void Write_UnwritablePlace_DoesNotThrow()
    {
        // A file where the folder should be: the crash log must never add a crash of its own
        var blocker = Path.Combine(_folder.FullName, "blocker");
        File.WriteAllText(blocker, "");

        var error = Record.Exception(() => new CrashLog(blocker).Write("Unhandled exception", new Exception("x")));

        Assert.Null(error);
    }

    [Fact]
    public void Write_NoException_StillWritesTheEntry()
    {
        var log = new CrashLog(_folder.FullName);

        log.Write("Unhandled exception", null);

        Assert.Contains("(no exception)", File.ReadAllText(log.Path));
    }

    private static long CurrentLength(CrashLog log) => File.Exists(log.Path) ? new FileInfo(log.Path).Length : 0;

    private static Exception Thrown(Exception exception)
    {
        try
        {
            throw exception;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
