using System.IO;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Reads Status.json into two reused buffers and parses it only when its bytes changed: the game
/// rewrites the file for every flag, pip or fuel change, and most writes repeat the last content.
/// Not thread-safe: one reader per watcher.
/// </summary>
internal sealed class StatusFileReader
{
	// Status.json is about 1 KB; grows only if a game update makes it bigger
	private const int InitialCapacity = 4096;
	private const int MaxSize = 1 << 20;

	private byte[] _current = new byte[InitialCapacity];
	private byte[] _previous = new byte[InitialCapacity];
	private int _previousLength = -1;

	/// <summary>
	/// True with the new status when the file changed and is complete. False when it is missing,
	/// locked, half written, too big or the same as last time.
	/// </summary>
	public bool TryReadChanged(string path, out GameStatus status)
	{
		status = default;

		int length;
		try
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);

			if (stream.Length > MaxSize)
				return false;
			if (stream.Length > _current.Length)
				_current = new byte[(int)stream.Length];

			length = 0;
			int read;
			while (length < _current.Length && (read = stream.Read(_current, length, _current.Length - length)) > 0)
				length += read;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Missing (game not started) or being replaced: the next notification retries
			return false;
		}

		var content = _current.AsSpan(0, length);
		if (length == _previousLength && content.SequenceEqual(_previous.AsSpan(0, _previousLength)))
			return false;

		if (!GameStatusParser.TryParse(content, out status))
			return false;

		// Keep these bytes as "last seen" and reuse the old buffer for the next read
		(_previous, _current) = (_current, _previous);
		_previousLength = length;
		return true;
	}

	/// <summary>Forgets the last content, so the next read reports the file even if unchanged.</summary>
	public void Reset() => _previousLength = -1;
}
