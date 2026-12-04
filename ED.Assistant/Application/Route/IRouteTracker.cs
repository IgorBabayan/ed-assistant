using ED.Assistant.Domain.Events;

namespace ED.Assistant.Application.Route;

/// <summary>
/// Combines the plotted route (NavRoute.json), the current system (journal) and the fuel in the
/// tank (Status.json) into <see cref="RouteProgress"/>.
/// </summary>
public interface IRouteTracker
{
	/// <summary>Progress on the plotted route, or null when there is none (or it is completed).</summary>
	RouteProgress? Current { get; }

	/// <summary>
	/// Raised on a background thread when the route, the position on it, the jumps the fuel lasts
	/// or the low-fuel state changes. Null when the route ends.
	/// </summary>
	event EventHandler<RouteProgress?>? ProgressChanged;

	/// <summary>The journal's current system and latest jump (its fuel use teaches the tracker).</summary>
	void OnJournal(long? currentSystemAddress, FSDJumpEvent? lastJump);
}
