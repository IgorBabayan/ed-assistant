using ED.Assistant.Domain.Route;

namespace ED.Assistant.Application.Route;

/// <summary>Follows the game's NavRoute.json (the plotted route) in the journal folder.</summary>
public interface INavRouteWatchService : IDisposable
{
	/// <summary>The plotted route, first entry the system it was plotted from; empty when none.</summary>
	IReadOnlyList<NavRouteEntry> Current { get; }

	/// <summary>Raised on a background thread when a route is plotted, changed or cleared.</summary>
	event EventHandler<IReadOnlyList<NavRouteEntry>>? RouteChanged;

	Task StartAsync(string journalFolder, CancellationToken cancellationToken = default);
	Task StopAsync();
}
