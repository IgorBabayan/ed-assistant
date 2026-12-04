using System.Globalization;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>The overlay's header: the current system and its biological signals.</summary>
public sealed record OverlaySystemDisplay
{
	private const string Biological = "$SAA_SignalType_Biological;";

	public const string WaitingText = "Waiting for the game…";

	/// <summary>Before the journal names a system: the header shows <see cref="WaitingText"/>, which is not copyable.</summary>
	public static OverlaySystemDisplay Waiting { get; } = new();

	/// <summary>The current system; empty while <see cref="IsWaiting"/>.</summary>
	public string SystemName { get; init; } = string.Empty;

	public bool IsWaiting => SystemName.Length == 0;

	/// <summary>"7 biological signals on 3 bodies"; empty when none.</summary>
	public string Biology { get; init; } = string.Empty;

	public bool HasBiology => Biology.Length > 0;

	public static OverlaySystemDisplay From(JournalState state)
	{
		var system = state.FSDJump?.StarSystem ?? state.Location?.StarSystem;
		if (string.IsNullOrWhiteSpace(system))
			return Waiting;

		// The FSS gives a body's count, the surface scan (DSS) the exact one: the higher is kept
		var bodies = new Dictionary<int, int>();
		foreach (var (bodyId, signals) in state.FSSSignals)
			Keep(bodyId, BioCount(signals.Signals));
		foreach (var (bodyId, signals) in state.SAASignals)
			Keep(bodyId, BioCount(signals.Signals));

		var total = bodies.Values.Sum();
		return new OverlaySystemDisplay
		{
			SystemName = system,
			Biology = total == 0
				? string.Empty
				: $"{Count(total, "biological signal")} on {Count(bodies.Count, "body", "bodies")}"
		};

		void Keep(int bodyId, int count)
		{
			if (count > 0)
				bodies[bodyId] = Math.Max(bodies.GetValueOrDefault(bodyId), count);
		}
	}

	private static int BioCount(IEnumerable<SignalItem>? signals) =>
		signals?.Where(s => string.Equals(s.TypeId, Biological, StringComparison.OrdinalIgnoreCase)).Sum(s => s.Count) ?? 0;

	private static string Count(int count, string noun, string? plural = null) =>
		count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? noun : plural ?? noun + "s");
}
