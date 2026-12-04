using System.Globalization;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Colonisation;

/// <summary>One commodity a construction site needs.</summary>
/// <param name="Key">"aluminium": the symbol, to match deliveries whatever their case.</param>
/// <param name="Payment">Credits paid per ton delivered.</param>
public sealed record ConstructionResource(string Key, string Name, int Required, int Provided, long Payment)
{
	public int Remaining => Math.Max(0, Required - Provided);
	public bool IsDone => Remaining == 0;

	/// <summary>0…100.</summary>
	public double Percent => Required > 0 ? Math.Min(100, 100.0 * Provided / Required) : 100;
}

/// <summary>A construction site: what it needs and how far it got.</summary>
/// <param name="Progress">0…1, as the depot last said (or worked out from deliveries since).</param>
/// <param name="Resources">Most tons still needed first; the delivered ones last.</param>
/// <param name="Updated">The last depot or delivery event (UTC).</param>
public sealed record ConstructionProject(
	long MarketId,
	string Name,
	string System,
	double Progress,
	bool IsComplete,
	bool IsFailed,
	IReadOnlyList<ConstructionResource> Resources,
	DateTime Updated)
{
	public bool IsActive => !IsComplete && !IsFailed;
	public int RequiredTons => Resources.Sum(r => r.Required);
	public int RemainingTons => Resources.Sum(r => r.Remaining);
	public int DeliveredTons => Resources.Sum(r => Math.Min(r.Provided, r.Required));

	/// <summary>Credits still to be paid for the commodities left.</summary>
	public long RemainingPayment => Resources.Sum(r => r.Remaining * r.Payment);

	/// <summary>Full holds of <paramref name="cargoCapacity"/> tons still to deliver; null without a hold.</summary>
	public int? TripsLeft(int cargoCapacity) =>
		cargoCapacity > 0 ? (RemainingTons + cargoCapacity - 1) / cargoCapacity : null;
}

/// <summary>
/// The commander's colonisation: the construction sites seen (keyed by their depot's market) and
/// the systems claimed. Depots name no station, so the last Docked event names the one docked at.
/// Immutable: each change makes a new log, so journal state snapshots share it.
/// </summary>
public sealed class ColonisationLog
{
	public static ColonisationLog Empty { get; } = new([], [], null);

	private ColonisationLog(ConstructionProject[] projects, string[] claims, (long MarketId, string Name, string System)? docked)
	{
		Projects = projects;
		Claims = claims;
		Docked = docked;
	}

	/// <summary>Active sites first, each group most recently updated first.</summary>
	public IReadOnlyList<ConstructionProject> Projects { get; }

	/// <summary>Systems claimed and not released, oldest first.</summary>
	public IReadOnlyList<string> Claims { get; }

	/// <summary>The station last docked at.</summary>
	public (long MarketId, string Name, string System)? Docked { get; }

	/// <summary>The active site updated last: the one being worked on.</summary>
	public ConstructionProject? Current => Projects.FirstOrDefault(p => p.IsActive);

	public ConstructionProject? Find(long marketId) => Projects.FirstOrDefault(p => p.MarketId == marketId);

	public ColonisationLog WithDocked(DockedEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var name = !string.IsNullOrWhiteSpace(e.StationNameLocalised) ? e.StationNameLocalised.Trim() : e.StationName?.Trim() ?? string.Empty;
		var system = e.StarSystem?.Trim() ?? string.Empty;
		var docked = (e.MarketId, name, system);

		// A site seen before docking here again (or named for the first time) takes the name
		var projects = Find(e.MarketId) is { } known && name.Length > 0 && (known.Name != name || known.System != system)
			? Order(Replace(known with { Name = name, System = system }))
			: [.. Projects];

		return new ColonisationLog(projects, [.. Claims], docked);
	}

	public ColonisationLog WithDepot(ColonisationConstructionDepotEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var known = Find(e.MarketId);
		var (name, system) = Docked is { } docked && docked.MarketId == e.MarketId
			? (docked.Name, docked.System)
			: (known?.Name ?? "Construction site", known?.System ?? string.Empty);

		var resources = (e.ResourcesRequired ?? [])
			.Where(r => !string.IsNullOrWhiteSpace(r.Name))
			.Select(r => new ConstructionResource(Key(r.Name), Display(r.Name, r.NameLocalised),
				Math.Max(0, r.RequiredAmount), Math.Max(0, r.ProvidedAmount), Math.Max(0, r.Payment)))
			.ToArray();

		return With(new ConstructionProject(e.MarketId, name, system, Math.Clamp(e.ConstructionProgress, 0, 1),
			e.ConstructionComplete, e.ConstructionFailed, Sort(resources), e.Timestamp));
	}

	/// <summary>Deliveries count at once; the depot's next event sets the figures straight.</summary>
	public ColonisationLog WithContribution(ColonisationContributionEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		if (Find(e.MarketId) is not { } project || e.Contributions is not { Count: > 0 } deliveries)
			return this;

		var delivered = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (var delivery in deliveries)
		{
			var key = Key(delivery.Name);
			delivered[key] = delivered.GetValueOrDefault(key) + Math.Max(0, delivery.Amount);
		}

		var resources = project.Resources
			.Select(r => delivered.TryGetValue(r.Key, out var amount) ? r with { Provided = r.Provided + amount } : r)
			.ToArray();
		var required = resources.Sum(r => r.Required);
		var progress = required > 0 ? (double)resources.Sum(r => Math.Min(r.Provided, r.Required)) / required : project.Progress;

		return With(project with
		{
			Resources = Sort(resources),
			Progress = Math.Max(project.Progress, progress),
			Updated = e.Timestamp
		});
	}

	public ColonisationLog WithClaim(ColonisationClaimEvent e)
	{
		if (string.IsNullOrWhiteSpace(e.StarSystem) || Claims.Contains(e.StarSystem.Trim(), StringComparer.OrdinalIgnoreCase))
			return this;
		return new ColonisationLog([.. Projects], [.. Claims, e.StarSystem.Trim()], Docked);
	}

	public ColonisationLog WithRelease(ColonisationClaimEvent e)
	{
		if (string.IsNullOrWhiteSpace(e.StarSystem))
			return this;
		var claims = Claims.Where(c => !string.Equals(c, e.StarSystem.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
		return claims.Length == Claims.Count ? this : new ColonisationLog([.. Projects], claims, Docked);
	}

	private ColonisationLog With(ConstructionProject project) => new(Order(Replace(project)), [.. Claims], Docked);

	private ConstructionProject[] Replace(ConstructionProject project) =>
		[.. Projects.Where(p => p.MarketId != project.MarketId), project];

	private static ConstructionProject[] Order(ConstructionProject[] projects) =>
	[
		.. projects
			.OrderByDescending(p => p.IsActive)
			.ThenByDescending(p => p.Updated)
	];

	private static ConstructionResource[] Sort(ConstructionResource[] resources) =>
	[
		.. resources
			.OrderBy(r => r.IsDone)
			.ThenByDescending(r => r.Remaining)
			.ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
	];

	/// <summary>"$Aluminium_name;" → "aluminium".</summary>
	internal static string Key(string symbol)
	{
		var key = symbol.Trim();
		if (key.StartsWith('$'))
			key = key[1..];
		if (key.EndsWith("_name;", StringComparison.OrdinalIgnoreCase))
			key = key[..^"_name;".Length];
		return key.TrimEnd(';').ToLowerInvariant();
	}

	private static string Display(string symbol, string? localised) =>
		!string.IsNullOrWhiteSpace(localised)
			? localised.Trim()
			: CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Key(symbol));
}
