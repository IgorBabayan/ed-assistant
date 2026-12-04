using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Watches Status.json. Change notifications only wake one background reader; bursts are
/// coalesced and identical writes are dropped by <see cref="StatusFileReader"/> before parsing,
/// so subscribers run only for real changes.
/// </summary>
internal sealed class StatusWatchService : IStatusWatchService, IAsyncDisposable
{
	internal const string FileName = "Status.json";

	// Short: the file is tiny and positions should feel live; long enough to merge a write burst
	private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(40);

	private readonly Lock _lock = new();
	private GameStatus? _current;

	private FileSystemWatcher? _watcher;
	private CancellationTokenSource? _cancellation;
	private Task _worker = Task.CompletedTask;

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
		if (!Directory.Exists(journalFolder))
			throw new DirectoryNotFoundException(journalFolder);

		var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
		{
			FullMode = BoundedChannelFullMode.DropWrite,
			SingleReader = true
		});

		var watcher = new FileSystemWatcher(journalFolder, FileName)
		{
			NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
		};
		watcher.Changed += (_, _) => changes.Writer.TryWrite(true);
		watcher.Created += (_, _) => changes.Writer.TryWrite(true);
		watcher.Renamed += (_, _) => changes.Writer.TryWrite(true);
		watcher.Error += (_, e) =>
		{
			Debug.WriteLine($"Status watcher error: {e.GetException()}");
			changes.Writer.TryWrite(true);
		};

		try
		{
			watcher.EnableRaisingEvents = true;
		}
		catch
		{
			watcher.Dispose();
			throw;
		}

		_watcher = watcher;
		_cancellation = new CancellationTokenSource();
		var token = _cancellation.Token;
		var path = IOPath.Combine(journalFolder, FileName);
		_worker = Task.Run(() => WatchAsync(path, changes.Reader, token), token);
		// Read the current file once: the game may already be running
		changes.Writer.TryWrite(true);
	}

	public async Task StopAsync()
	{
		_watcher?.Dispose();
		_watcher = null;
		_cancellation?.Cancel();
		try
		{
			await _worker.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}
		finally
		{
			_cancellation?.Dispose();
			_cancellation = null;
			_worker = Task.CompletedTask;
		}
	}

	public void Dispose() => StopAsync().GetAwaiter().GetResult();
	public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

	private async Task WatchAsync(string path, ChannelReader<bool> changes, CancellationToken cancellationToken)
	{
		var reader = new StatusFileReader();
		while (await changes.WaitToReadAsync(cancellationToken))
		{
			await Task.Delay(ReadDelay, cancellationToken);
			while (changes.TryRead(out _)) { }

			if (!reader.TryReadChanged(path, out var status))
				continue;

			Publish(status);
		}
	}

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
