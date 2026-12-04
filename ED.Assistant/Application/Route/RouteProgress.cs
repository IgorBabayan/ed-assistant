using ED.Assistant.Domain.Route;

namespace ED.Assistant.Application.Route;

/// <summary>Where the commander is on the plotted route, and whether the fuel lasts to a scoopable star.</summary>
/// <param name="Upcoming">The next few systems, nearest first.</param>
/// <param name="JumpsToScoopable">Jumps to the next scoopable star; null when none is left on the route.</param>
/// <param name="FuelJumps">Jumps the main tank lasts at the recent fuel use; null until both are known.</param>
public sealed record RouteProgress(
	NavRouteEntry Destination,
	int JumpsLeft,
	double DistanceLeft,
	IReadOnlyList<NavRouteEntry> Upcoming,
	int? JumpsToScoopable,
	int? FuelJumps)
{
	/// <summary>The tank runs dry before the next scoopable star (or the destination, when there is none).</summary>
	public bool IsFuelLow => FuelJumps is { } fuel && (JumpsToScoopable ?? JumpsLeft) > fuel;
}
