using System.Diagnostics;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Colonisation;

namespace ED.Assistant.Application.Colonisation;

/// <summary>Follows the game's Market.json (the last commodity market opened) in the journal folder.</summary>
public interface IMarketWatchService : IDisposable
{
	/// <summary>The last market read; null before the first one.</summary>
	StationMarket? Current { get; }

	/// <summary>Raised on a background thread when another market (or the same one, restocked) is read.</summary>
	event EventHandler<StationMarket>? MarketChanged;

	Task StartAsync(string journalFolder, CancellationToken cancellationToken = default);
	Task StopAsync();
}

/// <summary>
/// Watches Market.json. The game only writes it when the commodity market opens, so this is quiet;
/// the file is parsed only when its bytes changed.
/// </summary>
internal sealed class MarketWatchService : IMarketWatchService, IAsyncDisposable
{
	internal const string FileName = "Market.json";

	// A big market is ~150 KB
	private const int MaxSize = 4 << 20;
	private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(150);

	private readonly Lock _lock = new();
	private StationMarket? _current;
	private CompanionFileWatcher? _watcher;

	public StationMarket? Current
	{
		get
		{
			lock (_lock)
				return _current;
		}
	}

	public event EventHandler<StationMarket>? MarketChanged;

	public async Task StartAsync(string journalFolder, CancellationToken cancellationToken = default)
	{
		await StopAsync();
		cancellationToken.ThrowIfCancellationRequested();

		var reader = new ChangedFileReader(MaxSize);
		_watcher = CompanionFileWatcher.Start(journalFolder, FileName, ReadDelay, path =>
		{
			if (!reader.TryRead(path, out var content) || !StationMarket.TryParse(content, out var market))
				return;
			reader.Accept();
			Publish(market);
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

	// Internal so tests can feed markets without a file system watcher
	internal void Publish(StationMarket market)
	{
		lock (_lock)
			_current = market;

		try
		{
			MarketChanged?.Invoke(this, market);
		}
		catch (Exception ex)
		{
			// A failing subscriber must not stop the watcher
			Debug.WriteLine($"Market subscriber failed: {ex}");
		}
	}
}
