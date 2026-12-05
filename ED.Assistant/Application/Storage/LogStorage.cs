using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace ED.Assistant.Application.Storage;

internal class LogStorage : ILogStorage
{
	private readonly IJournalStateApplier _journalStateApplier;

	public LogStorage(IJournalStateApplier journalStateApplier) => _journalStateApplier = journalStateApplier;

	public async Task<JournalState> LoadLastLogsAsync(string logFolder, int days, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(logFolder);

		if (!Directory.Exists(logFolder))
		{
			throw new DirectoryNotFoundException(
				$"Journal folder '{logFolder}' does not exist.");
		}

		var allFiles = Directory
			.GetFiles(logFolder, "Journal.*.log")
			.Select(path => (
				Path: path,
				Parts: IOPath
					.GetFileNameWithoutExtension(path)
					.Split('.')))
			.Where(file => file.Parts.Length >= 2)
			.Select(file => (
				file.Path,
				Time: ParseTime(file.Parts[1])))
			.Where(file => file.Time is not null)
			.Select(file => (file.Path, Time: file.Time!.Value))
			.OrderBy(file => file.Time)
			.ThenBy(file => file.Path, StringComparer.Ordinal)
			.ToArray();

		if (allFiles.Length == 0)
		{
			throw new InvalidOperationException(
				"Journal files not found.");
		}

		var files = SelectWindow(allFiles, days);

		var state = new JournalState
		{
			FileName = files.Length == 1
				? IOPath.GetFileName(files[0])
				: $"{IOPath.GetFileName(files[^1])} " +
				  $"(+{files.Length - 1} earlier files)"
		};

		var timer = Stopwatch.StartNew();
		await _journalStateApplier.ApplyFromFilesAsync(
			state,
			files,
			cancellationToken).ConfigureAwait(false);
		Trace.WriteLine(LoadReport(files.Length, TotalBytes(files), timer.Elapsed));

		// Alerts are only announced for live lines (the watcher); old journals must not speak
		state.PendingAlerts.Clear();
		state.PendingAnnouncements.Clear();

		return state;
	}

	/// <summary>"Journal: read 12 files (38.4 MB) in 1,240 ms": how long a load takes, for the log.</summary>
	internal static string LoadReport(int files, long bytes, TimeSpan elapsed) =>
		string.Create(CultureInfo.InvariantCulture,
			$"Journal: read {files} file{(files == 1 ? "" : "s")} ({bytes / (1024.0 * 1024.0):0.0} MB) in {elapsed.TotalMilliseconds:#,0} ms");

	private static long TotalBytes(string[] files)
	{
		long total = 0;
		foreach (var file in files)
		{
			try
			{
				total += new FileInfo(file).Length;
			}
			catch (IOException)
			{
				// Rotated away meanwhile: not counted
			}
		}
		return total;
	}

	private static DateTime? ParseTime(string value)
	{
		return DateTime.TryParseExact(
			value,
			"yyyy-MM-ddTHHmmss",
			CultureInfo.InvariantCulture,
			DateTimeStyles.None,
			out var time)
			? time
			: null;
	}
	
	private static string[] SelectWindow((string Path, DateTime Time)[] files, int days)
	{
		if (days <= 0)
			return [..files.Select(f => f.Path)];

		// Journal file names use the game machine's local time
		var cutoff = DateTime.Now.AddDays(-days);

		var first = files.Length;
		for (var i = 0; i < files.Length; i++)
		{
			if (files[i].Time < cutoff)
				continue;

			first = i;
			break;
		}

		var start = Math.Max(0, first - 1);
		return [..files.Skip(start).Select(f => f.Path)];
	}
}