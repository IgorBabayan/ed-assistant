using System.Diagnostics;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Watches Status.json. Bursts of writes are coalesced by <see cref="CompanionFileWatcher"/> and
/// identical writes are dropped by <see cref="StatusFileReader"/> before parsing, so subscribers
/// run only for real changes.
/// </summary>
internal sealed class StatusWatchService : IStatusWatchService, IAsyncDisposable
{
	internal const string FileName = "Status.json";

	// Short: the file is tiny and positions should feel live; long enough to merge a write burst
	private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(40);

	private readonly Lock _lock = new();
	private GameStatus? _current;
	private CompanionFileWatcher? _watcher;

	public GameStatus? Current
	{
		get
		{
			lock (_lock)
				return _current;
		}
	}

	public event EventHandler<GameStatus>? StatusChanged;

	public async Task StartAsync(string journalFolder, CancellationToken cancellationToken = default)
	{
		await StopAsync();
		cancellationToken.ThrowIfCancellationRequested();

		// One reader per watcher: its buffers are only touched by the watcher's worker
		var reader = new StatusFileReader();
		_watcher = CompanionFileWatcher.Start(journalFolder, FileName, ReadDelay, path =>
		{
			if (reader.TryReadChanged(path, out var status))
				Publish(status);
		});
	}

	public async Task StopAsync()
	{
		var watcher = _watcher;
		_watcher = null;
		if (watcher is not null)
			await watcher.DisposeAsync().ConfigureAwait(false);
	}

	public void Dispose() => StopAsync().GetAwaiter().GetResult();
	public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

	// Internal so tests can feed statuses without a file system watcher
	internal void Publish(GameStatus status)
	{
		lock (_lock)
			_current = status;

		try
		{
			StatusChanged?.Invoke(this, status);
		}
		catch (Exception ex)
		{
			// A failing subscriber must not stop the watcher
			Debug.WriteLine($"Status subscriber failed: {ex}");
		}
	}
}
