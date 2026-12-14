using System.Globalization;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Types;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Helpers.Bodies;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>A body's surface mapping in the overlay. <see cref="Hidden"/> while the Explorer plugin is off.</summary>
public enum OverlayMapping
{
	Hidden,
	NotMapped,
	/// <summary>The surface scanner (DSS) is open on this body. The journal reports no probe progress, only the end.</summary>
	Mapping,
	Mapped
}

/// <summary>One biological signal of a body still to collect: being sampled (one or two samples), or still to find.</summary>
public sealed record OverlayBioDot(bool IsInProgress)
{
	public static OverlayBioDot InProgress { get; } = new(true);
	public static OverlayBioDot Remaining { get; } = new(false);

	public bool IsRemaining => !IsInProgress;
}

/// <summary>A row of the overlay's body list: picture, name and kind, mapping, and biology.</summary>
public sealed record OverlayBodyRow
{
	/// <summary>More dots than this would not fit the row: the count says the rest.</summary>
	public const int MaxDots = 6;

	public int BodyId { get; init; }

	/// <summary>"C 2": the body name without the system's.</summary>
	public string Name { get; init; } = string.Empty;

	/// <summary>"High Metal Content (TF)"; empty before the body is scanned.</summary>
	public string Kind { get; init; } = string.Empty;

	public bool HasKind => Kind.Length > 0;

	/// <summary>The Tag of the <c>Ellipse.ed-planet</c> picture (<see cref="BodyKinds"/>).</summary>
	public string PlanetKind { get; init; } = BodyKinds.Unknown;

	/// <summary>The most valuable body of the system: the crown.</summary>
	public bool IsBest { get; init; }

	/// <summary>
	/// "1.25 M Cr": what a valuable planet's data sells for mapped (the Explorer's estimate: first discovery and
	/// first mapping included). Empty for the other planets.
	/// </summary>
	public string ValueText { get; init; } = string.Empty;

	public bool HasValue => ValueText.Length > 0;

	/// <summary>The body the commander is at (near it, landed or on foot): the row is highlighted.</summary>
	public bool IsCurrent { get; init; }

	public OverlayMapping Mapping { get; init; } = OverlayMapping.Hidden;

	public bool ShowsMapping => Mapping != OverlayMapping.Hidden;
	public bool IsMapped => Mapping == OverlayMapping.Mapped;
	public bool IsMapping => Mapping == OverlayMapping.Mapping;
	public bool IsNotMapped => Mapping == OverlayMapping.NotMapped;

	/// <summary>"Mapped", "Mapping", "Not mapped".</summary>
	public string MappingText => Mapping switch
	{
		OverlayMapping.Mapped => "Mapped",
		OverlayMapping.Mapping => "Mapping",
		OverlayMapping.NotMapped => "Not mapped",
		_ => string.Empty
	};

	/// <summary>Biological signals on the body.</summary>
	public int BioTotal { get; init; }

	/// <summary>Species with three samples.</summary>
	public int BioCollected { get; init; }

	/// <summary>Species with one or two samples.</summary>
	public int BioInProgress { get; init; }

	public bool HasBio => BioTotal > 0;

	/// <summary>The species still to collect, by name (Exobiology page builder); empty before the catalogue is read.</summary>
	public OverlaySpeciesList Species { get; init; } = OverlaySpeciesList.Empty;
	public bool IsBioComplete => HasBio && BioCollected >= BioTotal;

	/// <summary>"2 / 4"; "–" when the body has no biology.</summary>
	public string BioText => HasBio
		? $"{BioCollected.ToString(CultureInfo.InvariantCulture)} / {BioTotal.ToString(CultureInfo.InvariantCulture)}"
		: "–";

	/// <summary>
	/// The samples still to do: in progress first, then remaining; at most <see cref="MaxDots"/>. Collected species
	/// get no dot (the count says how many). Read once per row by the view.
	/// </summary>
	public IReadOnlyList<OverlayBioDot> Dots
	{
		get
		{
			var count = Math.Min(Math.Max(BioTotal - BioCollected, 0), MaxDots);
			if (count == 0)
				return [];

			var dots = new OverlayBioDot[count];
			for (var i = 0; i < count; i++)
				dots[i] = i < BioInProgress ? OverlayBioDot.InProgress : OverlayBioDot.Remaining;
			return dots;
		}
	}
}

/// <summary>
/// The overlay's exobiology and explorer list for the current system. Biology comes from the FSS and surface
/// scans and the organic samples; only the samples still to do are shown, and a body whose species are all
/// collected leaves the list (unless the Explorer plugin still has it, valuable, to map). Mapping only while the
/// Explorer plugin runs, which also lists the valuable planets without biology: the Explorer's "Valuable Planets"
/// rule (terraformable, Earth-like, water and ammonia worlds, or worth 1 M Cr mapped). Without it only the bodies
/// with biology left. Built once per change of the journal state or of the focus
/// (surface scanner, nearby body); two equal displays compare equal, so an unchanged one isn't posted to the UI.
/// </summary>
public sealed class OverlayExplorationDisplay : IEquatable<OverlayExplorationDisplay>
{
	public static OverlayExplorationDisplay Empty { get; } = new([], 0, 0, false);

	private OverlayExplorationDisplay(IReadOnlyList<OverlayBodyRow> rows, int planets, int bioSignals, bool showsMapping)
	{
		Rows = rows;
		PlanetCount = planets;
		BioSignalCount = bioSignals;
		ShowsMapping = showsMapping;
	}

	/// <summary>In the system's order, as on the System page: each body after the one it orbits, moons after their planet.</summary>
	public IReadOnlyList<OverlayBodyRow> Rows { get; }

	public bool HasRows => Rows.Count > 0;

	/// <summary>Planets scanned in the system (the header's "Planets: 6").</summary>
	public int PlanetCount { get; }

	/// <summary>Biological signals in the system (the header's "Bio-signals: 9").</summary>
	public int BioSignalCount { get; }

	/// <summary>The Explorer plugin runs: the mapping column, the planet count and its legend show.</summary>
	public bool ShowsMapping { get; }

	public string PlanetText => PlanetCount.ToString(CultureInfo.InvariantCulture);
	public string BioSignalText => BioSignalCount.ToString(CultureInfo.InvariantCulture);

	/// <param name="state">The journal state (a snapshot: read only).</param>
	/// <param name="showsMapping">The Explorer plugin runs.</param>
	/// <param name="focus">Where the commander is and what is on screen, from Status.json.</param>
	/// <param name="species">The species still to collect per body (<see cref="OverlaySpeciesBuilder"/>); null lists none.</param>
	public static OverlayExplorationDisplay From(JournalState state, bool showsMapping, OverlayFocus focus,
		IReadOnlyDictionary<int, OverlaySpeciesList>? species = null)
	{
		var system = state.FSDJump?.StarSystem ?? state.Location?.StarSystem;
		if (string.IsNullOrWhiteSpace(system) || state.CurrentSystemAddress is not { } address)
			return Empty;

		var bodies = new Dictionary<int, BodyInfo>();

		// The FSS gives a body's count, the surface scan (DSS) the exact one: the higher is kept
		foreach (var signals in state.FSSSignals.Values)
			if (signals.SystemAddress == address)
				AddSignals(signals.BodyId, signals.BodyName, BioCount(signals.Signals));
		foreach (var signals in state.SAASignals.Values)
			if (signals.SystemAddress == address)
				AddSignals(signals.BodyId, signals.BodyName, BioCount(signals.Signals));

		var planets = 0;
		foreach (var scan in state.Scans.Values)
		{
			if (string.IsNullOrWhiteSpace(scan.PlanetClass) || scan.SystemAddress != address)
				continue;

			planets++;
			var body = Body(scan.BodyId, scan.BodyName);
			body.Scan = scan;
		}

		// Species sampled on each body: the latest scan of each says how far it got
		foreach (var organic in state.Organics)
		{
			if (organic.SystemAddress != address)
				continue;

			var body = Body(organic.BodyId, string.Empty);
			body.Species ??= new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
			body.Species[organic.SpeciesId] = organic.ScanType == ScanType.Analyse;
		}

		var rows = new List<(OverlayBodyRow Row, int[] Orbit)>(bodies.Count);
		var bioTotal = 0;
		var best = -1;
		var bestValue = 0L;
		foreach (var body in bodies.Values)
		{
			var collected = 0;
			var inProgress = 0;
			if (body.Species is not null)
				foreach (var done in body.Species.Values)
				{
					if (done)
						collected++;
					else
						inProgress++;
				}

			// Species sampled before the signals were counted (or without a scan) still count as signals
			var total = Math.Max(body.Signals, collected + inProgress);
			bioTotal += total;

			// A body without biology is listed only with the Explorer plugin, and only when valuable: the Explorer's
			// "Valuable Planets" (and the voice announcement) rule. A belt or a star is never a row.
			var estimate = BodyValues.Estimate(body.Scan);
			var isValuable = estimate is { IsNotable: true };
			if (total == 0 && (!showsMapping || !isValuable))
				continue;

			var name = body.Scan?.BodyName is { Length: > 0 } scanned ? scanned : body.Name;
			var mapping = !showsMapping ? OverlayMapping.Hidden
				: state.MappedBodies.Contains(body.BodyId) ? OverlayMapping.Mapped
				: SameBody(focus.MappingBody, name) ? OverlayMapping.Mapping
				: OverlayMapping.NotMapped;

			// Every species collected: nothing left to do here, unless the Explorer plugin still has it (valuable) to map
			if (total > 0 && collected >= total && (mapping is OverlayMapping.Hidden or OverlayMapping.Mapped || !isValuable))
				continue;

			var value = estimate?.BestValue ?? 0;

			rows.Add((new OverlayBodyRow
			{
				BodyId = body.BodyId,
				Name = ShortName(name, system),
				Kind = KindName(body.Scan?.PlanetClass, body.Scan?.TerraformState),
				PlanetKind = BodyKinds.From(body.Scan?.PlanetClass),
				ValueText = isValuable ? ValueText(value) : string.Empty,
				IsCurrent = SameBody(focus.NearBody, name),
				Mapping = mapping,
				BioTotal = total,
				BioCollected = collected,
				BioInProgress = inProgress,
				Species = species is not null && species.TryGetValue(body.BodyId, out var open) ? open : OverlaySpeciesList.Empty
			}, OrbitPath(body.BodyId, body.Scan)));

			if (value > bestValue)
			{
				bestValue = value;
				best = rows.Count - 1;
			}
		}

		if (best >= 0)
			rows[best] = (rows[best].Row with { IsBest = true }, rows[best].Orbit);

		// The system's order: by orbit path from the main star, so the list doesn't move while the system is explored
		rows.Sort(static (a, b) => CompareOrbits(a.Orbit, b.Orbit));

		var sorted = new OverlayBodyRow[rows.Count];
		for (var i = 0; i < sorted.Length; i++)
			sorted[i] = rows[i].Row;
		return new OverlayExplorationDisplay(sorted, planets, bioTotal, showsMapping);

		BodyInfo Body(int bodyId, string name)
		{
			if (!bodies.TryGetValue(bodyId, out var body))
				bodies[bodyId] = body = new BodyInfo(bodyId, name);
			else if (body.Name.Length == 0 && name.Length > 0)
				body.Name = name;
			return body;
		}

		void AddSignals(int bodyId, string name, int count)
		{
			if (count <= 0)
				return;
			var body = Body(bodyId, name);
			body.Signals = Math.Max(body.Signals, count);
		}
	}

	/// <summary>
	/// Where a body sits in the system: the body ids from the top of the system down to the body, from the Scan
	/// event's Parents (nearest first, barycentres included). "AB 3" = [0, 1, 4, 9]: under the AB barycentre.
	/// Without a scan only the body's own id is known.
	/// </summary>
	internal static int[] OrbitPath(int bodyId, ScanEvent? scan)
	{
		if (scan?.Parents is not { } parents)
			return [bodyId];

		var chain = parents as IReadOnlyCollection<Parent> ?? parents.ToList();
		var path = new int[chain.Count + 1];
		var i = chain.Count;
		path[i] = bodyId;
		foreach (var parent in chain)
			path[--i] = parent.BodyId;
		return path;
	}

	/// <summary>Depth-first through the system: siblings by body id (the game's own order), a body before its moons.</summary>
	internal static int CompareOrbits(int[] a, int[] b)
	{
		var length = Math.Min(a.Length, b.Length);
		for (var i = 0; i < length; i++)
		{
			var byId = a[i].CompareTo(b[i]);
			if (byId != 0)
				return byId;
		}
		return a.Length.CompareTo(b.Length);
	}

	/// <summary>"1.25 M Cr", "0.85 M Cr".</summary>
	internal static string ValueText(long credits) => $"{((decimal)credits).ToCompact()} Cr";

	/// <summary>"C 2" from "Schee Flyuae GC-I c24-443 C 2"; a body named otherwise keeps its name.</summary>
	internal static string ShortName(string bodyName, string systemName)
	{
		if (bodyName.Length > systemName.Length &&
		    bodyName.StartsWith(systemName, StringComparison.OrdinalIgnoreCase) &&
		    bodyName[systemName.Length] == ' ')
			return bodyName[(systemName.Length + 1)..].Trim();
		return bodyName;
	}

	/// <summary>"High Metal Content (TF)", "Earth-like World", "Class II Gas Giant"; empty when not scanned.</summary>
	internal static string KindName(string? planetClass, string? terraformState)
	{
		if (string.IsNullOrWhiteSpace(planetClass))
			return string.Empty;

		var name = planetClass.Trim().ToLowerInvariant() switch
		{
			"earthlike body" => "Earth-like World",
			"water world" => "Water World",
			"ammonia world" => "Ammonia World",
			"high metal content body" => "High Metal Content",
			"metal rich body" => "Metal Rich Body",
			"rocky body" => "Rocky Body",
			"rocky ice body" => "Rocky Ice Body",
			"icy body" => "Icy Body",
			"water giant" => "Water Giant",
			"helium rich gas giant" => "Helium Rich Gas Giant",
			"helium gas giant" => "Helium Gas Giant",
			"gas giant with water based life" => "Gas Giant (Water Life)",
			"gas giant with ammonia based life" => "Gas Giant (Ammonia Life)",
			"sudarsky class i gas giant" => "Class I Gas Giant",
			"sudarsky class ii gas giant" => "Class II Gas Giant",
			"sudarsky class iii gas giant" => "Class III Gas Giant",
			"sudarsky class iv gas giant" => "Class IV Gas Giant",
			"sudarsky class v gas giant" => "Class V Gas Giant",
			_ => planetClass.Trim()
		};
		return BodyValues.IsTerraformable(terraformState) ? name + " (TF)" : name;
	}

	private static bool SameBody(string? statusBody, string bodyName) =>
		statusBody is not null && bodyName.Length > 0 && string.Equals(statusBody, bodyName, StringComparison.OrdinalIgnoreCase);

	private static int BioCount(IEnumerable<SignalItem>? signals)
	{
		if (signals is null)
			return 0;

		var count = 0;
		foreach (var signal in signals)
			if (signal.TypeId == SignalType.Biological)
				count += signal.Count;
		return count;
	}

	public bool Equals(OverlayExplorationDisplay? other) =>
		other is not null &&
		(ReferenceEquals(this, other) ||
		 PlanetCount == other.PlanetCount &&
		 BioSignalCount == other.BioSignalCount &&
		 ShowsMapping == other.ShowsMapping &&
		 Rows.SequenceEqual(other.Rows));

	public override bool Equals(object? obj) => Equals(obj as OverlayExplorationDisplay);

	public override int GetHashCode() => HashCode.Combine(PlanetCount, BioSignalCount, ShowsMapping, Rows.Count);

	private sealed class BodyInfo(int bodyId, string name)
	{
		public int BodyId { get; } = bodyId;
		public string Name { get; set; } = name;
		public int Signals { get; set; }
		public ScanEvent? Scan { get; set; }
		/// <summary>Species id → collected (Analyse) or not yet.</summary>
		public Dictionary<string, bool>? Species { get; set; }
	}
}

/// <summary>From Status.json: the body the commander is at, and the one being mapped with the surface scanner.</summary>
public readonly record struct OverlayFocus(string? NearBody, string? MappingBody)
{
	public static OverlayFocus None => default;
}
