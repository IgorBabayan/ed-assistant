using ED.Assistant.Domain.Missions;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Missions;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "MISSIONS (3)": the destination of the mission that expires next (click to copy for the galaxy
/// map), then the soonest missions with their time left. Hidden without active missions.
/// </summary>
public sealed class MissionsOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	/// <summary>Missions listed under the headline; the overlay is narrow.</summary>
	internal const int MaxLines = 3;

	protected override bool ShowsTime => true;

	protected override object SourceOf(JournalState state) => state.Missions;

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) => Content(state.Missions, utcNow);

	internal static PluginOverlayContent? Content(MissionLog log, DateTime utcNow)
	{
		if (log.Count == 0)
			return null;

		// Expired ones fail anyway: the headline is where to go next
		var next = log.NextToExpire(utcNow) ?? log.Missions[0];
		var headline = string.IsNullOrWhiteSpace(next.DestinationSystem) ? next.Name : next.DestinationSystem;

		var lines = log.Missions
			.Take(MaxLines)
			.Select(m => $"{MissionDisplay.TimeLeft(m.TimeLeft(utcNow))} · {m.Name}")
			.ToList();
		if (log.Count > MaxLines)
			lines.Add($"+{log.Count - MaxLines} more");

		return new PluginOverlayContent($"MISSIONS ({log.Count})", headline, lines,
			CopyHeadline: !string.IsNullOrWhiteSpace(next.DestinationSystem));
	}
}
