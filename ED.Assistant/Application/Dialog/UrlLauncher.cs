using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ED.Assistant.Application.Dialog;

public interface IUrlLauncher
{
	/// <summary>Opens <paramref name="url"/> in the default browser; false when nothing could be opened.</summary>
	bool Open(string url);
}

/// <summary>
/// Opens web pages through the operating system: the shell on Windows, <c>open</c> on macOS,
/// <c>xdg-open</c> on Linux. The URL is one argument, never parsed by a shell.
/// </summary>
internal sealed class UrlLauncher : IUrlLauncher
{
	public bool Open(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
			return false;

		try
		{
			using var process = Process.Start(StartInfo(url, CurrentOs()));
			return true;
		}
		catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
		{
			Trace.WriteLine($"Can't open {url}: {ex.Message}");
			return false;
		}
	}

	internal static ProcessStartInfo StartInfo(string url, OSPlatform os)
	{
		if (os == OSPlatform.Windows)
			return new ProcessStartInfo(url) { UseShellExecute = true };

		var info = new ProcessStartInfo(os == OSPlatform.OSX ? "open" : "xdg-open")
		{
			UseShellExecute = false,
			CreateNoWindow = true
		};
		info.ArgumentList.Add(url);
		return info;
	}

	private static OSPlatform CurrentOs()
		=> OperatingSystem.IsWindows() ? OSPlatform.Windows
			: OperatingSystem.IsMacOS() ? OSPlatform.OSX
			: OSPlatform.Linux;
}
