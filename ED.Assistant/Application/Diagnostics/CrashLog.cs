using System.Diagnostics;
using System.IO;
using System.Text;

namespace ED.Assistant.Application.Diagnostics;

/// <summary>
/// Writes exceptions nothing caught to crash.log next to the settings, so a crash that closes the app
/// (on Linux there is often no terminal to show it) leaves its reason behind. The file keeps only the
/// newest entries: when it grows past <see cref="MaxBytes"/> the older half is dropped.
/// </summary>
internal sealed class CrashLog
{
	public const string FileName = "crash.log";
	internal const long MaxBytes = 256 * 1024;

	private readonly Lock _lock = new();

	public string Path { get; }

	public CrashLog(string folder) => Path = IOPath.Combine(folder, FileName);

	/// <summary>Never throws: it runs while the app is already failing.</summary>
	public void Write(string source, object? exception, DateTimeOffset? time = null)
	{
		try
		{
			var entry = new StringBuilder()
				.Append('[').Append((time ?? DateTimeOffset.Now).ToString("O")).Append("] ")
				.Append(source).Append(" (").Append(Environment.OSVersion).Append(')').AppendLine()
				.AppendLine(exception?.ToString() ?? "(no exception)")
				.AppendLine()
				.ToString();

			lock (_lock)
			{
				var folder = IOPath.GetDirectoryName(Path);
				if (!string.IsNullOrEmpty(folder))
					Directory.CreateDirectory(folder);
				Trim();
				File.AppendAllText(Path, entry);
			}
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Writing the crash log failed: {ex}");
		}
	}

	/// <summary>Hooks the process-wide handlers: unhandled exceptions and faulted tasks nobody awaited.</summary>
	public void Attach()
	{
		AppDomain.CurrentDomain.UnhandledException += (_, e) => Write("Unhandled exception", e.ExceptionObject);
		TaskScheduler.UnobservedTaskException += (_, e) => Write("Unobserved task exception", e.Exception);
	}

	private void Trim()
	{
		var info = new FileInfo(Path);
		if (!info.Exists || info.Length <= MaxBytes)
			return;

		var text = File.ReadAllText(Path);
		var keep = text[(text.Length / 2)..];
		// Start at an entry, not in the middle of a stack trace
		var start = keep.IndexOf("\n[", StringComparison.Ordinal);
		File.WriteAllText(Path, start >= 0 ? keep[(start + 1)..] : string.Empty);
	}
}
