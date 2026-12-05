using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ED.Assistant.Application.Storage;

/// <summary>
/// What a journal file read before contributes to the state: only its lines of events the state
/// listens to (a Music, ReceiveText or ShipTargeted line changes nothing), with the file's size
/// and time. A file with the same size and time is not read again at the next start: its lines
/// come from here.
/// <para>
/// One gzip text file next to config.json: a header with the format and the listened events
/// (a new app version that listens to other events starts over), then per journal a line
/// "F name length ticks lines kept" followed by its kept lines. Only the journals of the days
/// loaded are kept; anything unreadable is ignored and rebuilt.
/// </para>
/// </summary>
internal sealed class JournalLineCache
{
	internal const string FileName = "journal-cache.gz";
	private const string Format = "EDJC 1";

	/// <summary>One journal file as it was read.</summary>
	/// <param name="LineCount">All its lines, kept or not (for the Journal page's last lines).</param>
	/// <param name="Lines">Only the lines of events the state listens to, in order.</param>
	internal sealed record Entry(string Name, long Length, long LastWriteTicks, int LineCount, IReadOnlyList<string> Lines)
	{
		/// <summary>The file is still as it was when read.</summary>
		public bool Matches(FileInfo file) => file.Length == Length && file.LastWriteTimeUtc.Ticks == LastWriteTicks;
	}

	private readonly string _path;
	private readonly IReadOnlySet<string> _events;
	private readonly string _header;

	public JournalLineCache(string path, IReadOnlySet<string> events)
	{
		_path = path;
		_events = events;
		_header = $"{Format} {Hash(events)}";
	}

	/// <summary>The line is of an event the state listens to.</summary>
	public bool Keeps(string line) => JournalLine.ReadEventName(line) is { } name && _events.Contains(name);

	/// <summary>The journals read before, by file name; empty when there is no usable cache.</summary>
	public Dictionary<string, Entry> Load()
	{
		var entries = Empty();
		if (!File.Exists(_path))
			return entries;

		try
		{
			using var file = File.OpenRead(_path);
			using var gzip = new GZipStream(file, CompressionMode.Decompress);
			using var reader = new StreamReader(gzip, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 64 * 1024);
			if (reader.ReadLine() != _header)
				return entries;

			while (reader.ReadLine() is { } line)
			{
				var fields = line.Split('\t');
				if (fields.Length != 6 || fields[0] != "F"
				    || !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var length) || !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
				    || !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out var lineCount) || !int.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out var kept) || kept < 0)
					return Empty();

				var lines = new string[kept];
				for (var i = 0; i < kept; i++)
				{
					if (reader.ReadLine() is not { } text)
						return Empty(); // cut short: start over
					lines[i] = text;
				}
				entries[fields[1]] = new Entry(fields[1], length, ticks, lineCount, lines);
			}
			return entries;
		}
		catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Journal cache not read: {ex.Message}");
			return Empty();
		}
	}

	/// <summary>Replaces the cache with <paramref name="entries"/> (written aside, then moved over).</summary>
	public void Save(IEnumerable<Entry> entries)
	{
		try
		{
			Directory.CreateDirectory(IOPath.GetDirectoryName(_path)!);
			var temp = _path + ".tmp";
			using (var file = File.Create(temp))
			using (var gzip = new GZipStream(file, CompressionLevel.Fastest))
			using (var writer = new StreamWriter(gzip, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 64 * 1024))
			{
				writer.NewLine = "\n";
				writer.WriteLine(_header);
				foreach (var entry in entries)
				{
					writer.WriteLine(string.Create(CultureInfo.InvariantCulture,
						$"F\t{entry.Name}\t{entry.Length}\t{entry.LastWriteTicks}\t{entry.LineCount}\t{entry.Lines.Count}"));
					foreach (var line in entry.Lines)
						writer.WriteLine(line);
				}
			}
			File.Move(temp, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Journal cache not saved: {ex.Message}");
		}
	}

	private static Dictionary<string, Entry> Empty() => new(StringComparer.Ordinal);

	/// <summary>The listened events, sorted: another set means another cache.</summary>
	internal static string Hash(IReadOnlySet<string> events)
	{
		var text = string.Join('\n', events.Select(e => e.ToLowerInvariant()).Order(StringComparer.Ordinal));
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
	}
}
