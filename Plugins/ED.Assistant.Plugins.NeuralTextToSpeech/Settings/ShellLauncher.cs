using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Settings;

/// <summary>
/// Opens a folder in the file manager or a web page in the browser, through the operating system itself:
/// no window or UI-framework service is needed, so it works from any dialog.
/// </summary>
internal static class ShellLauncher
{
    /// <summary>Throws <see cref="InvalidOperationException"/> with the reason when nothing could be opened.</summary>
    public static void Open(string target)
    {
        try
        {
            using var process = Process.Start(StartInfo(target, CurrentOs()));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            throw new InvalidOperationException($"Can't open {target}: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Windows: the shell opens folders in Explorer and URLs in the default browser.
    /// macOS: <c>open</c>. Linux: <c>xdg-open</c>. The target is one argument, never parsed by a shell.
    /// </summary>
    internal static ProcessStartInfo StartInfo(string target, OSPlatform os)
    {
        if (os == OSPlatform.Windows)
            return new ProcessStartInfo(target) { UseShellExecute = true };

        var info = new ProcessStartInfo(os == OSPlatform.OSX ? "open" : "xdg-open")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        info.ArgumentList.Add(target);
        return info;
    }

    private static OSPlatform CurrentOs()
        => OperatingSystem.IsWindows() ? OSPlatform.Windows
            : OperatingSystem.IsMacOS() ? OSPlatform.OSX
            : OSPlatform.Linux;
}
