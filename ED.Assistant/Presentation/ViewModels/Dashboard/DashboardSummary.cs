namespace ED.Assistant.Presentation.ViewModels.Dashboard;

/// <summary>
/// Display strings for the shell header and the dashboard cards.
/// Built once per journal update off the UI thread, so the views bind plain strings.
/// </summary>
public sealed record DashboardSummary
{
	public const string Missing = "—";
	public const string DefaultCommander = "Commander";
	public const int FuelSegmentCount = 4;

	public static DashboardSummary Empty { get; } = new();

	public string CommanderName { get; init; } = DefaultCommander;

	/// <summary>Ship type, e.g. "Anaconda".</summary>
	public string Ship { get; init; } = Missing;

	/// <summary>Name the commander gave the ship (its ident when there's no name).</summary>
	public string ShipName { get; init; } = Missing;

	public string Credits { get; init; } = Missing;

	/// <summary>The system the commander is in now.</summary>
	public string SystemName { get; init; } = Missing;

	/// <summary>"High Security  ·  Democracy"; empty when the journal has neither.</summary>
	public string SystemDetails { get; init; } = string.Empty;

	public string Economy { get; init; } = Missing;

	public string Allegiance { get; init; } = Missing;

	public string Population { get; init; } = Missing;

	public string JumpDistance { get; init; } = Missing;

	public string FuelUsed { get; init; } = Missing;

	public string FuelLevel { get; init; } = Missing;

	/// <summary>Lit segments of the fuel gauge, 0..<see cref="FuelSegmentCount"/>.</summary>
	public int FuelSegments { get; init; }

	public string PopulationLine => $"Population: {Population}";

	public bool HasSystemDetails => SystemDetails.Length > 0;

	// One flag per gauge segment: the view lights each one with a style class
	public bool IsFuelSegment1Lit => FuelSegments >= 1;
	public bool IsFuelSegment2Lit => FuelSegments >= 2;
	public bool IsFuelSegment3Lit => FuelSegments >= 3;
	public bool IsFuelSegment4Lit => FuelSegments >= 4;
}
