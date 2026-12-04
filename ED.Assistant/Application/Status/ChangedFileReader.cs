using System.IO;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Reads a small file into two reused buffers and reports it only when its bytes differ from the
/// last accepted content: the game rewrites its companion files far more often than they change.
/// Not thread-safe: one reader per watcher.
/// </summary>
internal sealed class ChangedFileReader(int maxSize = ChangedFileReader.DefaultMaxSize)
{
	internal const int DefaultMaxSize = 1 << 20;
	private const int InitialCapacity = 4096;

	private byte[] _current = new byte[InitialCapacity];
	private byte[] _previous = new byte[InitialCapacity];
	private int _currentLength;
	private int _previousLength = -1;

	/// <summary>
	/// True with the file's bytes when they differ from the last accepted content. False when the
	/// file is missing, locked, too big or unchanged. The span is valid until the next read.
	/// </summary>
	public bool TryRead(string path, out ReadOnlySpan<byte> content)
	{
		content = default;
		try
		{
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.SequentialScan);

			if (stream.Length > maxSize)
				return false;
			if (stream.Length > _current.Length)
				_current = new byte[(int)stream.Length];

			var length = 0;
			int read;
			while (length < _current.Length && (read = stream.Read(_current, length, _current.Length - length)) > 0)
				length += read;
			_currentLength = length;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Missing (game not started) or being replaced: the next notification retries
			return false;
		}

		content = _current.AsSpan(0, _currentLength);
		return _currentLength != _previousLength || !content.SequenceEqual(_previous.AsSpan(0, _previousLength));
	}

	/// <summary>The last read parsed: keep it as "last seen" and reuse the old buffer next time.</summary>
	public void Accept()
	{
		(_previous, _current) = (_current, _previous);
		_previousLength = _currentLength;
	}

	/// <summary>Forgets the last content, so the next read reports the file even if unchanged.</summary>
	public void Reset() => _previousLength = -1;
}
