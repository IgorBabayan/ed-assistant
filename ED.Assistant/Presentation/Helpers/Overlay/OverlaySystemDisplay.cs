using System.Globalization;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>An overlay window's title bar: the current system, its biological signals and (Explorer) its planets.</summary>
public sealed record OverlaySystemDisplay
{
	private const string Biological = "$SAA_SignalType_Biological;";

	public const string WaitingText = "Waiting for the game…";

	/// <summary>Before the journal names a system: the title shows <see cref="WaitingText"/>, which is not copyable.</summary>
	public static OverlaySystemDisplay Waiting { get; } = new();

	/// <summary>The current system; empty while <see cref="IsWaiting"/>.</summary>
	public string SystemName { get; init; } = string.Empty;

	public bool IsWaiting => SystemName.Length == 0;

	/// <summary>Biological signals in the system ("Bio-signals: 9").</summary>
	public int BioSignals { get; init; }

	/// <summary>Planets scanned ("Planets: 6"); null hides the count (the Explorer plugin is off).</summary>
	public int? Planets { get; init; }

	public string BioSignalText => BioSignals.ToString(CultureInfo.InvariantCulture);
	public bool HasPlanets => Planets is not null;
	public string PlanetText => Planets?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

	/// <summary>The system and its biological signals, once per body: the higher of the FSS and the surface scan.</summary>
	public static OverlaySystemDisplay From(JournalState state)
	{
		var system = SystemOf(state);
		if (system is null)
			return Waiting;

		// The FSS gives a body's count, the surface scan (DSS) the exact one: the higher is kept
		var bodies = new Dictionary<int, int>();
		foreach (var (bodyId, signals) in state.FSSSignals)
			Keep(bodyId, BioCount(signals.Signals));
		foreach (var (bodyId, signals) in state.SAASignals)
			Keep(bodyId, BioCount(signals.Signals));

		return new OverlaySystemDisplay { SystemName = system, BioSignals = bodies.Values.Sum() };

		void Keep(int bodyId, int count)
		{
			if (count > 0)
				bodies[bodyId] = Math.Max(bodies.GetValueOrDefault(bodyId), count);
		}
	}

	/// <summary>The title from the exobiology &amp; explorer list, which already counted everything.</summary>
	public static OverlaySystemDisplay From(JournalState state, OverlayExplorationDisplay exploration) =>
		SystemOf(state) is { } system
			? new OverlaySystemDisplay
			{
				SystemName = system,
				BioSignals = exploration.BioSignalCount,
				Planets = exploration.ShowsMapping ? exploration.PlanetCount : null
			}
			: Waiting;

	private static string? SystemOf(JournalState state)
	{
		var system = state.FSDJump?.StarSystem ?? state.Location?.StarSystem;
		return string.IsNullOrWhiteSpace(system) ? null : system;
	}

	private static int BioCount(IEnumerable<SignalItem>? signals) =>
		signals?.Where(s => string.Equals(s.TypeId, Biological, StringComparison.OrdinalIgnoreCase)).Sum(s => s.Count) ?? 0;
}
