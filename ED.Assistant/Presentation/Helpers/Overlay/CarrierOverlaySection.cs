using ED.Assistant.Domain.Carriers;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Carriers;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "CARRIER": shown only while the carrier has a jump scheduled (the destination, click to copy,
/// and the time to departure) or is cooling down after one. Hidden the rest of the time.
/// </summary>
public sealed class CarrierOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	// The countdown moves with time
	protected override bool ShowsTime => true;

	protected override object? SourceOf(JournalState state) => state.Carrier;

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) => Content(state.Carrier, utcNow);

	internal static PluginOverlayContent? Content(FleetCarrier? carrier, DateTime utcNow)
	{
		var display = CarrierDisplay.From(carrier, utcNow);
		if (!display.HasPendingJump && !display.IsCoolingDown)
			return null;

		var lines = new List<string>(2) { display.JumpDetails };
		if (display.Fuel != "—")
			lines.Add($"Tritium {display.Fuel}");

		return display.HasPendingJump
			? new PluginOverlayContent("CARRIER JUMP", display.JumpTarget, lines, CopyHeadline: true)
			: new PluginOverlayContent("CARRIER", $"{display.JumpStatus} at {display.Location}", lines);
	}
}
