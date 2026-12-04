using System.Globalization;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Colonisation;

/// <summary>A construction site in the list.</summary>
/// <param name="Status">"62%", "Complete", "Failed".</param>
public sealed record ProjectRow(long MarketId, string Name, string System, double Percent, string Status, string Remaining, bool IsActive);

/// <summary>One commodity of the selected site.</summary>
/// <param name="Delivered">"120 / 510 t".</param>
/// <param name="Remaining">"390 t", or "Done".</param>
public sealed record ResourceRow(string Name, string Delivered, string Remaining, double Percent, bool IsDone, string Payment);

/// <summary>A needed commodity the last market opened sells.</summary>
/// <param name="Stock">"12,400 t in stock".</param>
/// <param name="Price">"3,412 cr".</param>
/// <param name="Buy">"Buy 390 t": what is left to deliver, up to the stock.</param>
public sealed record MarketRow(string Name, string Stock, string Price, string Buy);

/// <summary>The selected construction site, ready to bind.</summary>
public sealed record ProjectDetail
{
	public static ProjectDetail Empty { get; } = new();

	public bool HasProject { get; init; }
	public string Name { get; init; } = string.Empty;

	/// <summary>Click to copy; "—" when not known.</summary>
	public string System { get; init; } = "—";

	public string Progress { get; init; } = "—";
	public double Percent { get; init; }

	/// <summary>"8,450 t".</summary>
	public string Remaining { get; init; } = "—";

	/// <summary>"12 trips of 720 t"; "—" without a ship's hold known.</summary>
	public string Trips { get; init; } = "—";

	/// <summary>Credits still to be paid for the deliveries left: "27.3 M".</summary>
	public string Payment { get; init; } = "—";

	public IReadOnlyList<ResourceRow> Resources { get; init; } = [];

	/// <summary>A market was opened since the app started (and the site still needs something).</summary>
	public bool HasMarket { get; init; }

	/// <summary>"Jameson Memorial · Shinrarta Dezhra".</summary>
	public string MarketTitle { get; init; } = string.Empty;

	/// <summary>"Sells 3 of the 9 commodities still needed · a hold: 720 t for 1.9 M cr".</summary>
	public string MarketSummary { get; init; } = string.Empty;

	public IReadOnlyList<MarketRow> MarketRows { get; init; } = [];

	public static ProjectDetail From(ConstructionProject? project, int cargoCapacity) => From(project, cargoCapacity, null);

	/// <param name="market">The last market opened: what of the site's needs it sells.</param>
	public static ProjectDetail From(ConstructionProject? project, int cargoCapacity, StationMarket? market)
	{
		if (project is null)
			return Empty;

		var shopping = market is not null && project.IsActive && market.MarketId != project.MarketId
			? ConstructionShopping.For(project, market, cargoCapacity)
			: null;

		var trips = project.TripsLeft(cargoCapacity);
		return new ProjectDetail
		{
			HasProject = true,
			Name = project.Name,
			System = string.IsNullOrWhiteSpace(project.System) ? "—" : project.System,
			Progress = ColonisationDisplay.Status(project),
			Percent = Math.Round(project.Progress * 100, 1),
			Remaining = ColonisationDisplay.Tons(project.RemainingTons),
			Trips = trips is { } count && project.IsActive
				? $"{(count == 1 ? "1 trip" : $"{ColonisationDisplay.Number(count)} trips")} of {ColonisationDisplay.Tons(cargoCapacity)}"
				: "—",
			Payment = project.RemainingPayment > 0 ? ((decimal)project.RemainingPayment).ToCompact() : "—",
			Resources = [.. project.Resources.Select(Row)],
			HasMarket = shopping is not null,
			MarketTitle = shopping is null ? string.Empty : TitleOf(shopping.Market),
			MarketSummary = shopping is null ? string.Empty : SummaryOf(project, shopping, cargoCapacity),
			MarketRows = shopping is null ? [] : [.. shopping.Matches.Select(m => new MarketRow(
				m.Name,
				$"{ColonisationDisplay.Tons(m.Stock)} in stock",
				$"{ColonisationDisplay.Number(m.BuyPrice)} cr",
				$"Buy {ColonisationDisplay.Tons(m.Buy)}"))]
		};
	}

	private static string TitleOf(StationMarket market) =>
		string.IsNullOrWhiteSpace(market.StarSystem) ? market.StationName : $"{market.StationName} · {market.StarSystem}";

	/// <summary>"36,000 cr" below a million, "1.9 M cr" above.</summary>
	internal static string Credits(long credits) =>
		credits < 1_000_000
			? $"{credits.ToString("#,0", CultureInfo.InvariantCulture)} cr"
			: $"{((decimal)credits).ToCompact()} cr";

	internal static string SummaryOf(ConstructionProject project, ConstructionShopping shopping, int cargoCapacity)
	{
		var needed = project.Resources.Count(r => !r.IsDone);
		if (shopping.Matches.Count == 0)
			return "Sells none of the commodities still needed.";

		var sells = $"Sells {shopping.Matches.Count} of the {needed} commodities still needed";
		return cargoCapacity > 0 && shopping.HoldTons > 0
			? $"{sells} · a hold here: {ColonisationDisplay.Tons(shopping.HoldTons)} for {Credits(shopping.HoldCost)}"
			: sells + ".";
	}

	private static ResourceRow Row(ConstructionResource resource) => new(
		resource.Name,
		$"{ColonisationDisplay.Number(Math.Min(resource.Provided, resource.Required))} / {ColonisationDisplay.Tons(resource.Required)}",
		resource.IsDone ? "Done" : ColonisationDisplay.Tons(resource.Remaining),
		Math.Round(resource.Percent, 1),
		resource.IsDone,
		resource.Payment > 0 ? $"{ColonisationDisplay.Number((int)Math.Min(int.MaxValue, resource.Payment))} cr/t" : string.Empty);
}

/// <summary>The Colonisation page's list and texts.</summary>
public static class ColonisationDisplay
{
	public static IReadOnlyList<ProjectRow> Rows(ColonisationLog log) =>
	[
		.. log.Projects.Select(p => new ProjectRow(
			p.MarketId,
			p.Name,
			string.IsNullOrWhiteSpace(p.System) ? "—" : p.System,
			Math.Round(p.Progress * 100, 1),
			Status(p),
			p.IsActive ? $"{Tons(p.RemainingTons)} left" : string.Empty,
			p.IsActive))
	];

	/// <summary>"Claimed: Col 285 Sector AB-C d1, …"; empty without claims.</summary>
	public static string Claims(ColonisationLog log) =>
		log.Claims.Count == 0 ? string.Empty : "Claimed: " + string.Join(", ", log.Claims);

	internal static string Status(ConstructionProject project) =>
		project.IsComplete ? "Complete"
		: project.IsFailed ? "Failed"
		: $"{(project.Progress * 100).ToString("0.#", CultureInfo.InvariantCulture)}%";

	internal static string Tons(int tons) => $"{Number(tons)} t";

	internal static string Number(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);
}
