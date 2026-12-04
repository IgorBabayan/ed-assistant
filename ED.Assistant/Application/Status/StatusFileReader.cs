using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Reads Status.json and parses it only when its bytes changed: the game rewrites the file for
/// every flag, pip or fuel change, and most writes repeat the last content. Not thread-safe.
/// </summary>
internal sealed class StatusFileReader
{
	private readonly ChangedFileReader _file = new();

	/// <summary>
	/// True with the new status when the file changed and is complete. False when it is missing,
	/// locked, half written, too big or the same as last time.
	/// </summary>
	public bool TryReadChanged(string path, out GameStatus status)
	{
		status = default;
		if (!_file.TryRead(path, out var content) || !GameStatusParser.TryParse(content, out status))
			return false;

		_file.Accept();
		return true;
	}

	/// <summary>Forgets the last content, so the next read reports the file even if unchanged.</summary>
	public void Reset() => _file.Reset();
}
