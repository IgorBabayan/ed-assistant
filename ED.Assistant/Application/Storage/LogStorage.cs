using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Storage;

/// <summary>
/// Reads the journals of the last days into a new state. Journal files read before come from the
/// <see cref="JournalLineCache"/> (only their lines that change the state) when unchanged; new
/// and changed files, and the newest ones whose lines fill the Journal page, are read from disk.
/// A full read (days 0, the evaluator import) never uses the cache.
/// </summary>
internal class LogStorage : ILogStorage
{
	private readonly IJournalStateApplier _journalStateApplier;
	private readonly JournalLineCache? _cache;
	// Lines the Journal page keeps: the newest files holding them are always read in full
	private readonly int _pageLines;

	public LogStorage(IJournalStateApplier journalStateApplier) : this(journalStateApplier, (JournalLineCache?)null)
	{
	}

	public LogStorage(IJournalStateApplier journalStateApplier, IPathFinder paths)
		: this(journalStateApplier, new JournalLineCache(
			IOPath.Combine(IOPath.GetDirectoryName(paths.GetConfigPath()) ?? string.Empty, JournalLineCache.FileName),
			JournalStateApplier.SubscribedEvents))
	{
	}

	internal LogStorage(IJournalStateApplier journalStateApplier, JournalLineCache? cache,
		int pageLines = JournalLog.DefaultCapacity)
	{
		_journalStateApplier = journalStateApplier;
		_cache = cache;
		_pageLines = pageLines;
	}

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
				$"No journal files (Journal.*.log) in '{logFolder}'.");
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
		var fromCache = 0;
		if (_cache is null || days <= 0)
		{
			await _journalStateApplier.ApplyFromFilesAsync(
				state,
				files,
				cancellationToken).ConfigureAwait(false);
		}
		else
		{
			fromCache = await ApplyWithCacheAsync(state, files, _cache, cancellationToken).ConfigureAwait(false);
		}
		Trace.WriteLine(LoadReport(files.Length, fromCache, TotalBytes(files), timer.Elapsed));

		// Alerts are only announced for live lines (the watcher); old journals must not speak
		state.PendingAlerts.Clear();
		state.PendingAnnouncements.Clear();

		return state;
	}

	/// <summary>
	/// The files in order, each from the cache when it is unchanged and not among the newest
	/// (those fill the Journal page with every line). Returns how many came from the cache; the
	/// cache is rewritten when anything was read from disk or a file left the window.
	/// </summary>
	private async Task<int> ApplyWithCacheAsync(JournalState state, string[] files, JournalLineCache cache,
		CancellationToken cancellationToken)
	{
		var cached = cache.Load();
		var plan = Plan(files, cached, _pageLines);
		var fresh = new List<JournalLineCache.Entry>();

		await _journalStateApplier.ApplyFromLinesAsync(state, LinesAsync(plan, cache, fresh, cancellationToken),
			cancellationToken).ConfigureAwait(false);

		// Unchanged entries carry over; files read from disk replace theirs; files out of the window go
		var read = fresh.ToDictionary(f => f.Name, StringComparer.Ordinal);
		var entries = plan
			.Select(p => read.GetValueOrDefault(p.Name) ?? p.Cached)
			.OfType<JournalLineCache.Entry>()
			.ToList();
		// Rewritten only when something changed: the newest files are read on every start anyway
		var changed = entries.Count != cached.Count || fresh.Any(f =>
			!cached.TryGetValue(f.Name, out var old) || old.Length != f.Length || old.LastWriteTicks != f.LastWriteTicks);
		if (changed)
			cache.Save(entries);

		return plan.Count(p => p.UseCache);
	}

	/// <param name="Cached">The cache's entry when it still matches the file.</param>
	/// <param name="UseCache">Replay <paramref name="Cached"/> instead of reading the file.</param>
	internal sealed record FilePlan(string Path, string Name, FileInfo Info, JournalLineCache.Entry? Cached, bool UseCache);

	/// <summary>
	/// Which files come from the cache: unchanged ones, except the newest files holding the last
	/// <paramref name="logCapacity"/> lines (the Journal page shows those, every line, from disk).
	/// Those lines also give the last event and the recent events (50) of any kind, so skipping
	/// unlistened lines of older files changes nothing.
	/// </summary>
	internal static List<FilePlan> Plan(string[] files, IReadOnlyDictionary<string, JournalLineCache.Entry> cached, int logCapacity)
	{
		var plan = new List<FilePlan>(files.Length);
		foreach (var path in files)
		{
			var info = new FileInfo(path);
			var name = info.Name;
			var entry = cached.TryGetValue(name, out var e) && e.Matches(info) ? e : null;
			plan.Add(new FilePlan(path, name, info, entry, entry is not null));
		}

		// Newest first: lines are counted until the Journal page is full
		var lines = 0;
		for (var i = plan.Count - 1; i >= 0 && lines < logCapacity; i--)
		{
			// A file without a known count counts as none: one more file is read in full instead
			lines += plan[i].Cached?.LineCount ?? 0;
			plan[i] = plan[i] with { UseCache = false };
		}
		return plan;
	}

	private async IAsyncEnumerable<string> LinesAsync(List<FilePlan> plan, JournalLineCache cache,
		List<JournalLineCache.Entry> fresh, [EnumeratorCancellation] CancellationToken cancellationToken)
	{
		foreach (var file in plan)
		{
			if (file.UseCache && file.Cached is { } entry)
			{
				foreach (var line in entry.Lines)
					yield return line;
				continue;
			}

			// Size and time before reading: if the game writes meanwhile, the entry won't match next time
			var length = file.Info.Length;
			var ticks = file.Info.LastWriteTimeUtc.Ticks;
			var kept = new List<string>();
			var count = 0;
			await foreach (var line in JournalStateApplier.ReadFileLinesAsync(file.Path, cancellationToken).ConfigureAwait(false))
			{
				count++;
				if (cache.Keeps(line))
					kept.Add(line);
				yield return line;
			}
			fresh.Add(new JournalLineCache.Entry(file.Name, length, ticks, count, kept));
		}
	}

	/// <summary>"Journal: read 12 files (10 from the cache, 38.4 MB) in 240 ms": how long a load takes, for the log.</summary>
	internal static string LoadReport(int files, int fromCache, long bytes, TimeSpan elapsed) =>
		string.Create(CultureInfo.InvariantCulture,
			$"Journal: read {files} file{(files == 1 ? "" : "s")} ({(fromCache > 0 ? $"{fromCache} from the cache, " : "")}{bytes / (1024.0 * 1024.0):0.0} MB) in {elapsed.TotalMilliseconds:#,0} ms");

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