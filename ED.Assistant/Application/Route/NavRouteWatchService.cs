using System.Diagnostics;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Route;

namespace ED.Assistant.Application.Route;

/// <summary>
/// Watches NavRoute.json. The game rewrites it when a route is plotted or cleared, so this is
/// quiet; the file is parsed only when its bytes changed.
/// </summary>
internal sealed class NavRouteWatchService : INavRouteWatchService, IAsyncDisposable
{
	internal const string FileName = "NavRoute.json";

	// Long plotted routes are a few hundred KB at most
	private const int MaxSize = 8 << 20;
	private static readonly TimeSpan ReadDelay = TimeSpan.FromMilliseconds(100);

	private readonly Lock _lock = new();
	private IReadOnlyList<NavRouteEntry> _current = [];
	private CompanionFileWatcher? _watcher;

	public IReadOnlyList<NavRouteEntry> Current
	{
		get
		{
			lock (_lock)
				return _current;
		}
	}

	public event EventHandler<IReadOnlyList<NavRouteEntry>>? RouteChanged;

	public async Task StartAsync(string journalFolder, CancellationToken cancellationToken = default)
	{
		await StopAsync();
		cancellationToken.ThrowIfCancellationRequested();

		var reader = new ChangedFileReader(MaxSize);
		_watcher = CompanionFileWatcher.Start(journalFolder, FileName, ReadDelay, path =>
		{
			if (!reader.TryRead(path, out var content) || !NavRouteParser.TryParse(content, out var route))
				return;
			reader.Accept();
			Publish(route);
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

	// Internal so tests can feed routes without a file system watcher
	internal void Publish(IReadOnlyList<NavRouteEntry> route)
	{
		lock (_lock)
		{
			// An empty route rewritten as empty is not news
			if (route.Count == 0 && _current.Count == 0)
				return;
			_current = route;
		}

		try
		{
			RouteChanged?.Invoke(this, route);
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Route subscriber failed: {ex}");
		}
	}
}
