using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Powerplay;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "POWERPLAY": merits this session, the way to the next rank, and who holds the current system.
/// Shown while pledged, hidden otherwise.
/// </summary>
public sealed class PowerplayOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	protected override object SourceOf(JournalState state) => state.Powerplay;

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) => Content(state.Powerplay, utcNow);

	internal static PluginOverlayContent? Content(PowerplayStatus status, DateTime utcNow)
	{
		if (!status.IsPledged)
			return null;

		var display = PowerplayDisplay.From(status, utcNow);
		var lines = new List<string>(2) { $"{display.Rank} · {display.NextRank}" };
		if (display.HasSystem)
		{
			var state = display.State.Length > 0 ? $"{display.State} · " : string.Empty;
			var control = display.Control.Length > 0 ? $" {display.Control}" : string.Empty;
			lines.Add($"{state}{display.Controller}{control}");
		}

		var headline = status.SessionMerits > 0 ? $"+{PowerplayDisplay.Number(status.SessionMerits)} merits" : display.Power;
		return new PluginOverlayContent("POWERPLAY", headline, lines);
	}
}
