using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Channels;
using ED.Assistant.Application.Colonisation;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Missions;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Plugins;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.Safety;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Application.JournalLoading;

internal sealed class JournalWatchService : IJournalWatchService, IAsyncDisposable
{
	private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(150);
	// Windows can hold back change notifications for a file another process keeps open (the game
	// keeps its journal open), so a quiet moment, such as selling data while docked, could go unread
	// for minutes. Every interval the journal's real length is checked; only growth wakes the reader.
	internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);
	private readonly IJournalStateStore _stateStore;
	private readonly IJournalStateApplier _journalStateApplier;
	private readonly IEvaluatorSyncService _evaluatorSync;
	private readonly BioSignalAlerter _alertService;
	private readonly IStatusWatchService _statusWatch;
	private readonly ISampleDistanceTracker _sampleTracker;
	private readonly INavRouteWatchService _routeWatch;
	private readonly IRouteTracker _routeTracker;
	private readonly IPluginJournalPublisher? _plugins;
	private readonly IMissionExpiryWatcher? _missionExpiry;
	// Listens to the Status.json this service starts watching; stops with the app
	private readonly ShipSafetyMonitor? _safety;
	// Market.json: what the last market opened sells, for the Colonisation page
	private readonly IMarketWatchService? _marketWatch;
	
	private FileSystemWatcher? _watcher;
	private CancellationTokenSource? _cancellation;
	private Task _worker = Task.CompletedTask;
	private Task _poller = Task.CompletedTask;

	// The journal being read and how far: written by the reader, read by the poller. One reference,
	// so the poller never sees a file paired with another file's position.
	private volatile JournalTail? _tail;

	// The folder is listed only when a journal appeared, another one changed, or the watcher
	// overflowed; otherwise each change reads just the journal being written. A folder holds
	// years of journals: listing and sorting them on every write (several times a second) was waste.
	private int _rescan = 1;
	private volatile string? _currentName;
	
	public bool IsRunning => _watcher is not null;

	public JournalWatchService(IJournalStateStore stateStore, IJournalStateApplier journalStateApplier,
		IEvaluatorSyncService evaluatorSync, BioSignalAlerter bioAlerter, BioSignalAlerter alertService,
		IStatusWatchService statusWatch, ISampleDistanceTracker sampleTracker,
		INavRouteWatchService routeWatch, IRouteTracker routeTracker, IPluginJournalPublisher? plugins = null,
		IMissionExpiryWatcher? missionExpiry = null, ShipSafetyMonitor? safety = null,
		IMarketWatchService? marketWatch = null)
	{
		_stateStore = stateStore;
		_journalStateApplier = journalStateApplier;
		_evaluatorSync = evaluatorSync;
		_alertService = alertService;
		_statusWatch = statusWatch;
		_sampleTracker = sampleTracker;
		_routeWatch = routeWatch;
		_routeTracker = routeTracker;
		_plugins = plugins;
		_missionExpiry = missionExpiry;
		_safety = safety;
		_marketWatch = marketWatch;
	}

	public async Task StartAsync(string logFolder, CancellationToken cancellationToken = default)
	{
		await StopAsync();
		cancellationToken.ThrowIfCancellationRequested();
		if (!Directory.Exists(logFolder))
			throw new DirectoryNotFoundException(logFolder);

		var changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
		{
			FullMode = BoundedChannelFullMode.DropWrite,
			SingleReader = true
		});
		var currentFile = GetLatestLogFile(logFolder);
		var position = currentFile is null ? 0 : FindLastLineEnd(currentFile);
		var watcher = new FileSystemWatcher(logFolder, "Journal.*.log")
		{
			NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
		};
		Interlocked.Exchange(ref _rescan, 1);
		_currentName = currentFile is null ? null : IOPath.GetFileName(currentFile);
		watcher.Changed += (_, e) =>
		{
			if (!string.Equals(e.Name, _currentName, StringComparison.Ordinal))
				Interlocked.Exchange(ref _rescan, 1);
			changes.Writer.TryWrite(true);
		};
		watcher.Created += (_, _) => Rescan(changes.Writer);
		watcher.Renamed += (_, _) => Rescan(changes.Writer);
		watcher.Error += (_, e) =>
		{
			Debug.WriteLine($"Journal watcher error: {e.GetException()}");
			Rescan(changes.Writer);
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
		_tail = currentFile is null ? null : new JournalTail(currentFile, position);
		_worker = Task.Run(() => WatchAsync(logFolder, currentFile, position, changes.Reader, token), token);
		_poller = Task.Run(() => PollAsync(() => _tail, changes.Writer, PollInterval, token), token);
		// Catch writes/rotation between taking the initial position and enabling the watcher.
		changes.Writer.TryWrite(true);

		// Status.json lives next to the journals: positions for the sample distance tracker
		try
		{
			await _statusWatch.StartAsync(logFolder, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Debug.WriteLine($"Status watcher failed to start: {ex}");
		}

		// NavRoute.json too: the plotted route for the route tracker, placed by the loaded journals
		var loaded = _stateStore.CurrentState;
		_routeTracker.OnJournal(loaded.CurrentSystemAddress, loaded.FSDJump);
		// Missions loaded from the journals: those close to expiring are said while the game runs
		_missionExpiry?.OnMissions(loaded.Missions, IsPlaying(loaded));
		try
		{
			await _routeWatch.StartAsync(logFolder, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Debug.WriteLine($"Route watcher failed to start: {ex}");
		}

		if (_marketWatch is not null)
		{
			try
			{
				await _marketWatch.StartAsync(logFolder, cancellationToken);
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				Debug.WriteLine($"Market watcher failed to start: {ex}");
			}
		}
	}

	private void Stop()
	{
		_missionExpiry?.Stop();
		_watcher?.Dispose();
		_watcher = null;
		_cancellation?.Cancel();
	}

	public async Task StopAsync()
	{
		Stop();
		await _statusWatch.StopAsync().ConfigureAwait(false);
		await _routeWatch.StopAsync().ConfigureAwait(false);
		if (_marketWatch is not null)
			await _marketWatch.StopAsync().ConfigureAwait(false);
		try
		{
			// Both, even when one was cancelled before it started
			await Task.WhenAll(_worker, _poller).ConfigureAwait(false);
		}
		catch (OperationCanceledException)
		{
		}
		finally
		{
			_cancellation?.Dispose();
			_cancellation = null;
			_tail = null;
		}
	}

	public void Dispose()
	{
		StopAsync().GetAwaiter().GetResult();
		_safety?.Dispose();
	}

	public async ValueTask DisposeAsync()
	{
		await StopAsync().ConfigureAwait(false);
		_safety?.Dispose();
	}

	private async Task WatchAsync(string folder, string? currentFile, long position,
		ChannelReader<bool> changes, CancellationToken cancellationToken)
	{
		// Only "something changed" matters, not the values: wait for a signal, let the writes
		// settle, then drain every signal queued meanwhile (including the one that woke us)
		while (await changes.WaitToReadAsync(cancellationToken))
		{
			await Task.Delay(ReadDelay, cancellationToken);
			while (changes.TryRead(out _)) { }

			try
			{
				var files = currentFile is null || Interlocked.Exchange(ref _rescan, 0) == 1
					? ListFrom(folder, currentFile)
					: [currentFile];
                foreach (var path in files)
                {
                    if (currentFile is not null && string.CompareOrdinal(IOPath.GetFileName(path), IOPath.GetFileName(currentFile)) < 0)
                        continue;
                    if (!string.Equals(path, currentFile, StringComparison.Ordinal))
                    {
                        currentFile = path;
                        position = 0;
                    }
                    position = await ReadNewLinesAsync(path, position, cancellationToken);
                    _tail = new JournalTail(path, position);
                }
				_currentName = currentFile is null ? null : IOPath.GetFileName(currentFile);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				Interlocked.Exchange(ref _rescan, 1); // the journal may have moved: list again next time
				Debug.WriteLine($"Journal read failed: {ex}");
			}
		}
	}

	/// <summary>
	/// Wakes the reader when the journal grew past what was read, whether or not a change
	/// notification came. An idle check costs one open of the file and a size query: no read,
	/// no allocation beyond the handle. A file that grew once by a partial line (the game is still
	/// writing it) wakes the reader once, not every interval.
	/// </summary>
	internal static async Task PollAsync(Func<JournalTail?> tail, ChannelWriter<bool> changes,
		TimeSpan interval, CancellationToken cancellationToken)
	{
		using var timer = new PeriodicTimer(interval);
		long signalledLength = -1;
		try
		{
			while (await timer.WaitForNextTickAsync(cancellationToken))
			{
				if (tail() is not { } current || UnreadLength(current) is not { } length)
					continue;
				if (length == signalledLength)
					continue;

				signalledLength = length;
				changes.TryWrite(true);
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	/// <summary>
	/// The journal's length when it holds bytes past <see cref="JournalTail.Position"/>, else null.
	/// Read from an open handle: the size the folder listing reports can lag while the game writes.
	/// </summary>
	internal static long? UnreadLength(JournalTail tail)
	{
		try
		{
			using var handle = File.OpenHandle(tail.Path, FileMode.Open, FileAccess.Read,
				FileShare.ReadWrite | FileShare.Delete);
			var length = RandomAccess.GetLength(handle);
			// Shorter than read: truncated or replaced, the reader starts it over
			return length != tail.Position ? length : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Moved or deleted: the folder watcher reports what replaced it
			return null;
		}
	}

	private void Rescan(ChannelWriter<bool> changes)
	{
		Interlocked.Exchange(ref _rescan, 1);
		changes.TryWrite(true);
	}

	/// <summary>The journals from <paramref name="currentFile"/> on (by name, so by time), oldest first.</summary>
	internal static string[] ListFrom(string folder, string? currentFile)
	{
		var current = currentFile is null ? null : IOPath.GetFileName(currentFile);
		// Filter before sorting: only the newest one or two journals are left to sort
		return
		[
			.. Directory.EnumerateFiles(folder, "Journal.*.log")
				.Where(path => current is null || string.CompareOrdinal(IOPath.GetFileName(path), current) >= 0)
				.OrderBy(IOPath.GetFileName, StringComparer.Ordinal)
		];
	}

	private async Task<long> ReadNewLinesAsync(string path, long position, CancellationToken cancellationToken)
	{
		var (lines, nextPosition) = await ReadCompleteLinesAsync(path, position, cancellationToken);
		PublishToPlugins(path, position, nextPosition, lines);
		if (lines.Count == 0 && _stateStore.CurrentState.PendingEvaluatorChanges.Count == 0)
			return nextPosition;

		// Published states are never mutated by the watcher; readers can safely enumerate them.
		var state = _stateStore.CurrentState.CreateSnapshot();
		state.FileName = IOPath.GetFileName(path);
		await _journalStateApplier.ApplyFromLinesAsync(state, AsAsyncLines(lines, cancellationToken), cancellationToken);
		
		var systemName = state.FSDJump?.StarSystem ?? state.Location?.StarSystem;
		await TrackSamplesAsync(state.PendingAnnouncements, cancellationToken);
		// Cheap when nothing moved: the tracker ignores a jump it has already seen
		_routeTracker.OnJournal(state.CurrentSystemAddress, state.FSDJump);
		// Cheap when nothing changed: the watcher compares the log by reference
		_missionExpiry?.OnMissions(state.Missions, IsPlaying(state));
		_alertService.Publish(state.PendingAlerts, systemName);
		state.PendingAlerts.Clear();
		_alertService.PublishAnnouncements(state.PendingAnnouncements, systemName);
		state.PendingAnnouncements.Clear();

		
		try
		{
			await _evaluatorSync.SyncAsync(state, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Debug.WriteLine($"Evaluator sync failed; changes retained for retry: {ex}");
		}
		finally
		{
			// Preserve pending database changes for retry if sync failed.
			if (!cancellationToken.IsCancellationRequested)
				_stateStore.Update(state);
		}
		return nextPosition;
	}

	// Plugins get the lines already read here instead of reading the journal again
	private void PublishToPlugins(string path, long position, long nextPosition, List<string> lines)
	{
		if (lines.Count == 0 || _plugins is not { HasLineSubscribers: true } plugins)
			return;

		// A truncated file is read again from 0 (see ReadCompleteLinesAsync)
		var start = nextPosition < position ? 0 : position;

		try
		{
			plugins.PublishLines(IOPath.GetFileName(path), start, nextPosition, lines);
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Plugin journal publish failed: {ex}");
		}
	}

	/// <summary>Logged in and not shut down: mission warnings are only said while the game runs.</summary>
	private static bool IsPlaying(JournalState state) => state.Session is { End: null };

	// Pins each live sample to the current Status.json position (before the announcements are cleared)
	private async Task TrackSamplesAsync(List<Announcement> announcements, CancellationToken cancellationToken)
	{
		if (announcements.Count == 0)
			return;

		var samples = announcements.OfType<SampleAlert>().ToArray();
		if (samples.Length == 0)
			return;

		try
		{
			await _sampleTracker.OnSamplesAsync(samples, cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Debug.WriteLine($"Sample tracking failed: {ex}");
		}
	}

	// Internal (not private) so ED.Assistant.Tests can exercise partial-line handling directly
	// ReSharper disable once MemberCanBePrivate.Global
	internal static async Task<(List<string> Lines, long Position)> ReadCompleteLinesAsync(
		string path, long position, CancellationToken cancellationToken = default)
	{
		await using var stream = new FileStream(path, new FileStreamOptions
		{
			Mode = FileMode.Open,
			Access = FileAccess.Read,
			Share = FileShare.ReadWrite | FileShare.Delete,
			Options = FileOptions.Asynchronous | FileOptions.SequentialScan
		});
		if (position > stream.Length)
			position = 0;
		stream.Seek(position, SeekOrigin.Begin);

		var lines = new List<string>();
		var buffer = new byte[64 * 1024];
		// The start of a line that continues in the next block
		using var carry = new MemoryStream();
		var blockStart = position;
		int read;
		while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
		{
			var block = buffer.AsSpan(0, read);
			var start = 0;
			int newline;
			while ((newline = block[start..].IndexOf((byte)'\n')) >= 0)
			{
				var end = start + newline;
				string text;
				if (carry.Length > 0)
				{
					carry.Write(block[start..end]);
					text = Encoding.UTF8.GetString(carry.GetBuffer(), 0, (int)carry.Length);
					carry.SetLength(0);
				}
				else
				{
					text = Encoding.UTF8.GetString(block[start..end]);
				}

				text = text.TrimEnd('\r');
				if (position == 0)
					text = text.TrimStart('\uFEFF');
				if (!string.IsNullOrWhiteSpace(text))
					lines.Add(text);
				position = blockStart + end + 1;
				start = end + 1;
			}

			carry.Write(block[start..]);
			blockStart += read;
		}
		// Bytes after the last newline are read again once the game completes the record.
		return (lines, position);
	}

	private static async IAsyncEnumerable<string> AsAsyncLines(IEnumerable<string> lines,
		[System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
	{
		foreach (var line in lines)
		{
			cancellationToken.ThrowIfCancellationRequested();
			yield return line;
		}
		await Task.CompletedTask;
	}

    private static long FindLastLineEnd(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[4096];
        var end = stream.Length;
        while (end > 0)
        {
            var start = Math.Max(0, end - buffer.Length);
            stream.Position = start;
            var count = stream.Read(buffer, 0, (int)(end - start));
            for (var i = count - 1; i >= 0; i--)
                if (buffer[i] == (byte)'\n')
                    return start + i + 1;
            end = start;
        }
        return 0;
    }

	private static string? GetLatestLogFile(string folder) => Directory.EnumerateFiles(folder, "Journal.*.log")
		.OrderByDescending(IOPath.GetFileName, StringComparer.Ordinal)
		.FirstOrDefault();
}

/// <summary>The journal being read and the byte offset just after the last complete line read.</summary>
internal sealed record JournalTail(string Path, long Position);
