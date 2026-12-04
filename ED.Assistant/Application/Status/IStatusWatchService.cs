using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Status;

/// <summary>Follows the game's live Status.json (position, flags) in the journal folder.</summary>
public interface IStatusWatchService : IDisposable
{
	/// <summary>The latest status read, or null before the first one.</summary>
	GameStatus? Current { get; }

	/// <summary>Raised on a background thread, only when the file content changed.</summary>
	event EventHandler<GameStatus>? StatusChanged;

	Task StartAsync(string journalFolder, CancellationToken cancellationToken = default);
	Task StopAsync();
}
