using System.Globalization;
using ED.Assistant.Application.Route;
using ED.Assistant.Domain.Route;

namespace ED.Assistant.Presentation.Helpers.Dashboard;

/// <summary>One of the next systems on the route.</summary>
/// <param name="Kind">"Scoop", "Neutron", "White dwarf" or "No scoop".</param>
public sealed record RouteStopDisplay(string Name, string StarClass, string Kind, bool IsScoopable, bool IsHazard)
{
	/// <summary>"K · Scoop".</summary>
	public string Label { get; } = StarClass + " · " + Kind;

	public static RouteStopDisplay From(NavRouteEntry entry) => new(
		entry.StarSystem,
		string.IsNullOrEmpty(entry.StarClass) ? "?" : entry.StarClass,
		entry.IsScoopable ? "Scoop" : entry.IsNeutron ? "Neutron" : entry.IsWhiteDwarf ? "White dwarf" : "No scoop",
		entry.IsScoopable,
		entry.IsNeutron || entry.IsWhiteDwarf);
}

/// <summary>Ready-to-bind texts for the dashboard's route card.</summary>
public sealed record RouteDisplay
{
	public static RouteDisplay Hidden { get; } = new();

	public bool IsVisible { get; init; }
	public bool IsFuelLow { get; init; }

	/// <summary>"Route to Colonia".</summary>
	public string Title { get; init; } = string.Empty;

	/// <summary>"23 jumps · 812.4 ly".</summary>
	public string Summary { get; init; } = string.Empty;

	/// <summary>"Fuel for 6 jumps · scoopable star in 2 jumps".</summary>
	public string Fuel { get; init; } = string.Empty;

	public IReadOnlyList<RouteStopDisplay> Upcoming { get; init; } = [];

	public static RouteDisplay From(RouteProgress? progress)
	{
		if (progress is null)
			return Hidden;

		var upcoming = new RouteStopDisplay[progress.Upcoming.Count];
		for (var i = 0; i < upcoming.Length; i++)
			upcoming[i] = RouteStopDisplay.From(progress.Upcoming[i]);

		return new RouteDisplay
		{
			IsVisible = true,
			IsFuelLow = progress.IsFuelLow,
			Title = "Route to " + progress.Destination.StarSystem,
			Summary = Jumps(progress.JumpsLeft) + " · " +
			          progress.DistanceLeft.ToString("#,0.0", CultureInfo.InvariantCulture) + " ly",
			Fuel = FuelText(progress),
			Upcoming = upcoming
		};
	}

	private static string FuelText(RouteProgress progress)
	{
		var scoop = progress.JumpsToScoopable switch
		{
			null => "no scoopable star ahead",
			1 => "scoopable star next jump",
			{ } jumps => "scoopable star in " + Jumps(jumps)
		};

		return progress.FuelJumps is { } fuel
			? "Fuel for " + Jumps(fuel) + " · " + scoop
			// Fuel use is learnt from the jumps made while the assistant runs
			: "Fuel use known after the next jump · " + scoop;
	}

	internal static string Jumps(int count) =>
		count == 1 ? "1 jump" : count.ToString("#,0", CultureInfo.InvariantCulture) + " jumps";
}
