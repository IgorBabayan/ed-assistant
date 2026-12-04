using System.Globalization;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.System;
using ED.Assistant.Extensions;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.System;

public partial class SystemBodyNodeViewModel : BaseViewModel
{
	public string Name { get; }

	public string Type { get; }

	public int BodyId { get; }

	public ScanEvent? Scan { get; }

	public ObservableCollection<SystemBodyNodeViewModel> Children { get; } = [];

	/// <summary>Bodies start expanded: the whole system is visible at a glance.</summary>
	[ObservableProperty]
	public partial bool IsExpanded { get; set; } = true;

	public bool IsStar => !string.IsNullOrWhiteSpace(Scan?.StarType);

	public bool IsPlanet => !string.IsNullOrWhiteSpace(Scan?.PlanetClass);

	public MaterialIconKind TypeIcon => Type switch
	{
		"Star" => MaterialIconKind.WhiteBalanceSunny,
		"Planet" => MaterialIconKind.Earth,
		"Belt Cluster" => MaterialIconKind.ScatterPlot,
		_ => MaterialIconKind.HelpCircleOutline
	};

	public string DistanceLs =>
		Scan is null ? "-" : $"{Scan.DistanceFromArrivalLS:N0} ls";

	public string RadiusKm =>
		Scan is null ? "-" : $"{Scan.Radius / 1000:N0} km";

	public string SurfaceTemperatureK =>
		Scan is null ? "-" : $"{Scan.SurfaceTemperature:N0} K";

	public string Gravity =>
		Scan is null ? "-" : $"{Scan.SurfaceGravity / 9.80665:N2} g";

	public string Mass =>
		Scan is null ? "-" :
		IsStar ? $"{Scan.StellarMass:N2} SM"
			   : $"{Scan.MassEM:N2} EM";

	/// <summary>Star age in millions of years.</summary>
	public string Age => Scan is null ? "-" : $"{Scan.Age:N0} My";

	public string ScanType => Scan is null || string.IsNullOrWhiteSpace(Scan.ScanType) ? "-" : Scan.ScanType;

	public string Atmosphere => Scan is null || string.IsNullOrWhiteSpace(Scan.Atmosphere) ? "None" : Scan.Atmosphere;

	public string TerraformState => Scan is null || string.IsNullOrWhiteSpace(Scan.TerraformState)
		? "Not terraformable"
		: Scan.TerraformState;

	/// <summary>What the body's data sells for (estimates); null for belts and unscanned bodies.</summary>
	public BodyEstimate? Estimate { get; }

	public bool HasValue => Estimate is not null;

	/// <summary>"737,434 cr": sold as scanned.</summary>
	public string ScanValue => Estimate is { } estimate ? Credits(estimate.ScanValue) : "-";

	/// <summary>"4,433,370 cr" once mapped; "-" for stars, which can't be mapped.</summary>
	public string MappedValue => Estimate?.MappedValue is { } mapped ? Credits(mapped) : "-";

	/// <summary>Worth mapping: a kind explorers look for, or a million credits or more mapped.</summary>
	public bool IsValuable => Estimate?.IsNotable == true;

	/// <summary>The tree's badge for a valuable body: "4.43 M".</summary>
	public string ValueBadge => Estimate is { IsNotable: true } estimate ? ((decimal)estimate.BestValue).ToCompact() : string.Empty;

	public ObservableCollection<SignalItemViewModel> Signals { get; } = [];

	public bool HasSignals => Signals.Count > 0;

	public int SignalsTotalCount => Signals.Sum(x => x.Count);

	public SystemBodyNodeViewModel(SystemBodyNode node)
		: this(node, node.Children.Select(child => new SystemBodyNodeViewModel(child))) { }

	/// <summary>A node with already built (filtered, sorted) children.</summary>
	private SystemBodyNodeViewModel(SystemBodyNode node, IEnumerable<SystemBodyNodeViewModel> children)
	{
		Name = node.Name;
		Type = node.Type;
		BodyId = node.BodyId;
		Scan = node.Scan;
		// Once per body: the tree is rebuilt only when the system's scans change
		Estimate = BodyValues.Estimate(node.Scan);

		foreach (var child in children)
			Children.Add(child);

		foreach (var signal in node.Signals?.Signals ?? [])
			Signals.Add(new SignalItemViewModel(signal));
	}

	/// <summary>
	/// The body tree of the System page. Bodies whose name contains <paramref name="search"/>
	/// (and that have signals, with <paramref name="onlyWithSignals"/>) are kept with their parents,
	/// so a match is always shown where it orbits. Siblings are listed by distance from the arrival
	/// star with <paramref name="sortByDistance"/>, otherwise in the journal's order.
	/// </summary>
	public static IReadOnlyList<SystemBodyNodeViewModel> BuildTree(IEnumerable<SystemBodyNode> roots,
		string? search = null, bool onlyWithSignals = false, bool sortByDistance = false)
	{
		var text = search?.Trim();
		var filtering = !string.IsNullOrEmpty(text) || onlyWithSignals;

		bool Matches(SystemBodyNode node) =>
			(string.IsNullOrEmpty(text) || node.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) &&
			(!onlyWithSignals || node.Signals?.Signals?.Any(s => s.Count > 0) == true);

		IEnumerable<SystemBodyNode> Order(IEnumerable<SystemBodyNode> nodes) => sortByDistance
			? nodes.OrderBy(n => n.Scan?.DistanceFromArrivalLS ?? double.MaxValue)
				.ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase)
			: nodes;

		SystemBodyNodeViewModel? Build(SystemBodyNode node)
		{
			var children = Order(node.Children).Select(Build).OfType<SystemBodyNodeViewModel>().ToList();

			return filtering && children.Count == 0 && !Matches(node)
				? null
				: new SystemBodyNodeViewModel(node, children);
		}

		return Order(roots).Select(Build).OfType<SystemBodyNodeViewModel>().ToList();
	}

	private static string Credits(long credits) => $"{credits.ToString("#,0", CultureInfo.InvariantCulture)} cr";

	/// <summary>The body with <paramref name="id"/> anywhere in <paramref name="bodies"/>, or null.</summary>
	public static SystemBodyNodeViewModel? Find(IEnumerable<SystemBodyNodeViewModel> bodies, int? id)
	{
		if (id is null)
			return null;

		foreach (var body in bodies)
		{
			if (body.BodyId == id)
				return body;
			if (Find(body.Children, id) is { } child)
				return child;
		}

		return null;
	}
}

public sealed class SignalItemViewModel
{
	public string Type { get; }
	public string Name { get; }
	public int Count { get; }

	public SignalItemViewModel(SignalItem signal)
	{
		Type = signal.TypeId;
		Name = string.IsNullOrWhiteSpace(signal.Name)
			? signal.TypeId
			: signal.Name;
		Count = signal.Count;
	}
}
