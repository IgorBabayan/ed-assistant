using ED.Assistant.Domain.Mining;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Mining;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "MINING": the last prospect, then refined tons with the rate and the limpets left. Shown once
/// the session has mining in it, hidden otherwise.
/// </summary>
public sealed class MiningOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	// The rate moves with time
	protected override bool ShowsTime => true;

	protected override object SourceOf(JournalState state) => state.Mining;

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) => Content(state.Mining, utcNow);

	internal static PluginOverlayContent? Content(MiningStats stats, DateTime utcNow)
	{
		if (!stats.HasActivity)
			return null;

		var display = MiningDisplay.From(stats, utcNow);
		var lines = new List<string>(3);
		if (display.HasProspect)
			lines.Add(display.LastProspectDetails);
		lines.Add(display.Rate == "—" ? $"Refined {display.Refined}" : $"Refined {display.Refined} · {display.Rate}");
		lines.Add($"Limpets {display.Limpets} · prospected {display.Prospected}");

		return new PluginOverlayContent("MINING",
			display.HasProspect ? display.LastProspectHeadline : "No prospect yet",
			lines);
	}
}
