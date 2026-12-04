using System.Diagnostics;
using System.IO;
using System.Threading.Channels;

namespace ED.Assistant.Application.Status;

/// <summary>
/// Follows one of the game's companion files next to the journals (Status.json, NavRoute.json...).
/// Change notifications only wake one background reader; a burst of writes is coalesced into one
/// <c>onChanged</c> call. The first call happens at start, for a file the game already wrote.
/// </summary>
internal sealed class CompanionFileWatcher : IAsyncDisposable
{
	private readonly FileSystemWatcher _watcher;
	private readonly CancellationTokenSource _cancellation = new();
	private readonly Task _worker;

	private CompanionFileWatcher(string folder, string fileName, TimeSpan readDelay, Action<string> onChanged)
	{
		var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
		{
			FullMode = BoundedChannelFullMode.DropWrite,
			SingleReader = true
		});

		_watcher = new FileSystemWatcher(folder, fileName)
		{
			NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
		};
		_watcher.Changed += (_, _) => changes.Writer.TryWrite(true);
		_watcher.Created += (_, _) => changes.Writer.TryWrite(true);
		_watcher.Renamed += (_, _) => changes.Writer.TryWrite(true);
		_watcher.Error += (_, e) =>
		{
			Debug.WriteLine($"{fileName} watcher error: {e.GetException()}");
			changes.Writer.TryWrite(true);
		};

		try
		{
			_watcher.EnableRaisingEvents = true;
		}
		catch
		{
			_watcher.Dispose();
			_cancellation.Dispose();
			throw;
		}

		var path = IOPath.Combine(folder, fileName);
		var token = _cancellation.Token;
		_worker = Task.Run(() => WatchAsync(path, readDelay, onChanged, changes.Reader, token), token);
		changes.Writer.TryWrite(true);
	}

	/// <param name="onChanged">Called on a background thread with the file's full path, never concurrently.</param>
	public static CompanionFileWatcher Start(string folder, string fileName, TimeSpan readDelay, Action<string> onChanged)
	{
		if (!Directory.Exists(folder))
			throw new DirectoryNotFoundException(folder);
		return new CompanionFileWatcher(folder, fileName, readDelay, onChanged);
	}

	public async ValueTask DisposeAsync()
	{
		_watcher.Dispose();
		await _cancellation.CancelAsync().ConfigureAwait(false);
		try
		{
			await _worker.ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}
		finally
		{
			_cancellation.Dispose();
		}
	}

	private static async Task WatchAsync(string path, TimeSpan readDelay, Action<string> onChanged,
		ChannelReader<bool> changes, CancellationToken cancellationToken)
	{
		while (await changes.WaitToReadAsync(cancellationToken))
		{
			await Task.Delay(readDelay, cancellationToken);
			while (changes.TryRead(out _)) { }

			try
			{
				onChanged(path);
			}
			catch (Exception ex)
			{
				// A failing reader or subscriber must not stop the watcher
				Debug.WriteLine($"{IOPath.GetFileName(path)} handling failed: {ex}");
			}
		}
	}
}
